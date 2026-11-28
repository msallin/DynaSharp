using System.Diagnostics.CodeAnalysis;
using System.Runtime.ExceptionServices;
using Microsoft.Extensions.Logging;

namespace DynaSharp.Credentials;

/// <summary>
/// Holds the temporary credentials of a remote source (container endpoint, instance metadata, web identity) and refreshes them before they
/// expire, with the windows of botocore's <c>RefreshableCredentials</c>.
/// </summary>
/// <remarks>
/// <para>
/// The same <see cref="AwsCredentials"/> instance is returned until a refresh produces new ones, because the signer caches
/// its derived key per instance. A call that only returns the current credentials, which is every call but one per refresh outside the
/// mandatory period, costs one clock read and takes no lock.
/// </para>
/// <para>
/// With less than 15 minutes left (advisory period) a fetch starts in the background and every caller keeps using the current
/// credentials, so a slow or failing source never delays a request. If the fetch fails, a warning is logged and the next one
/// starts after <see cref="AdvisoryRetryInterval"/>; the same pause follows a fetch that succeeds, for credentials that are in the advisory period
/// as they arrive. botocore makes one caller wait and tries again on every call, which costs
/// seconds per request during an outage of the source. With less than 10 minutes left (mandatory period) every caller waits for
/// the fetch, and a failure is thrown.
/// </para>
/// <para>
/// Credentials that are already in the mandatory period as they arrive (a <c>credential_process</c> that hands out leases of 5 minutes)
/// would make every caller wait for a fetch, on every call. They are served without waiting until <see cref="ShortLeaseMargin"/> before
/// they expire (half of what was left as they arrived, if that is less), and refreshed in the background meanwhile, at most once per
/// <see cref="AdvisoryRetryInterval"/>. Expired credentials are never served.
/// </para>
/// <para>
/// There is at most one fetch at a time (single flight), also across the first load. It runs on its own, independent of the
/// cancellation tokens of the callers, so a caller that gives up never cancels the fetch for the others; it only stops waiting.
/// No lock is held while a fetch runs, and no thread is blocked.
/// </para>
/// <para>
/// The windows trust the expiration, which can be wrong: the source may renew late, or a session may be revoked. <see cref="Drop"/> is
/// for the service saying so. It forgets the credentials, which makes every caller wait for the next fetch, as with none at all.
/// It compares instances, because that is what tells apart the credentials a request used from their replacement: requests that
/// fail one after the other with the same credentials drop them once, so together they cause one fetch.
/// </para>
/// </remarks>
internal sealed class RefreshingCredentialsCache
{
    /// <summary>Gets the time before expiry from which a fetch runs in the background while every caller keeps using the current credentials.</summary>
    public static readonly TimeSpan AdvisoryWindow = TimeSpan.FromMinutes(15);

    /// <summary>Gets the time before expiry in which every caller waits for a refresh.</summary>
    public static readonly TimeSpan MandatoryWindow = TimeSpan.FromMinutes(10);

    /// <summary>Gets the pause after a failed fetch in the advisory period.</summary>
    public static readonly TimeSpan AdvisoryRetryInterval = TimeSpan.FromSeconds(30);

    /// <summary>Gets the time before expiry until which credentials that arrived in the mandatory period are served without waiting.</summary>
    public static readonly TimeSpan ShortLeaseMargin = TimeSpan.FromMinutes(1);

    private readonly string _source;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger _logger;
    private readonly Func<ValueTask<CredentialsOutcome>> _fetch;
    private readonly Lock _gate = new();

    // Written under _gate, read without it on the fast path.
    private AwsCredentials? _current;
    private Serving? _serving;
    private TaskCompletionSource<FetchResult>? _flight;
    private DateTimeOffset _nextAdvisoryFetch;

    // Until when _current, which arrived in the mandatory period, is served as if it were in the advisory one. MinValue for any other.
    private DateTimeOffset _shortLeaseUntil = DateTimeOffset.MinValue;
    private bool _everFetched;

    /// <summary>
    /// Initializes a new instance of the <see cref="RefreshingCredentialsCache"/> class.
    /// </summary>
    /// <param name="source">Names the source in logs, for example <c>container credentials endpoint</c>.</param>
    /// <param name="timeProvider">
    /// The clock expiry is judged on. For a provider that a client created this is the clock of the client, corrected from the responses of the
    /// service: expirations are times of the service, so on a local clock that is behind, the windows below would open too late.
    /// </param>
    /// <param name="logger">Receives a warning for a failed refresh.</param>
    /// <param name="fetch">
    /// Fetches new credentials. It runs without a cancellation token and must bound its own duration. A broken source throws
    /// <see cref="CredentialsUnavailableException"/> or answers <see cref="CredentialsOutcome.Broken"/>. An answer of
    /// <see cref="CredentialsOutcome.DoesNotApply"/> lets the default chain move on, which only the last source of the chain can afford.
    /// </param>
    public RefreshingCredentialsCache(string source, TimeProvider timeProvider, ILogger logger, Func<ValueTask<CredentialsOutcome>> fetch)
    {
        _source = source;
        _timeProvider = timeProvider;
        _logger = logger;
        _fetch = fetch;
    }

    /// <summary>Gets credentials that are valid for long enough, fetching them if needed.</summary>
    /// <param name="cancellationToken">Stops this caller from waiting. It does not cancel the fetch.</param>
    /// <returns>The credentials, or why the source has none (only possible while no credentials are held: before the first fetch, or after <see cref="Drop"/>).</returns>
    /// <exception cref="CredentialsUnavailableException">A fetch failed and the credentials are in the mandatory refresh period or missing.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public ValueTask<CredentialsOutcome> GetAsync(CancellationToken cancellationToken)
    {
        var serving = Volatile.Read(ref _serving);
        var now = _timeProvider.GetUtcNow();
        return serving is not null && now.UtcTicks < serving.UntilTicks
            ? ValueTask.FromResult(CredentialsOutcome.Found(serving.Credentials))
            : GetSlowAsync(now, cancellationToken);
    }

    /// <summary>Forgets credentials the service rejected, whatever their expiration says. Nothing is fetched here: that is the next <see cref="GetAsync"/>.</summary>
    /// <param name="rejected">The instance that was rejected. If it is not the current one it was replaced already, and nothing happens.</param>
    public void Drop(AwsCredentials rejected)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_current, rejected))
            {
                return;
            }

            _current = null;
            _serving = null;
        }

        CredentialsLog.ExpiredCredentialsDropped(_logger, _source);
    }

    private static bool ExpiresWithin(AwsCredentials credentials, DateTimeOffset now, TimeSpan window) =>
        credentials.Expiration is { } expiration && expiration - now < window;

    // Called under _gate, so that _shortLeaseUntil belongs to current.
    private bool IsMandatory(AwsCredentials? current, DateTimeOffset now) =>
        current is null || (ExpiresWithin(current, now, MandatoryWindow) && now >= _shortLeaseUntil);

    // Called under _gate, after every change of what GetSlowAsync would do. The fast path serves _current until the first instant at which
    // GetSlowAsync would do anything but return it: the end of the period before the advisory one, then the next advisory fetch, unless one
    // runs, and the start of the mandatory period.
    private void PublishServing()
    {
        if (_current is not { } current)
        {
            _serving = null;
            return;
        }

        long until;
        if (current.Expiration is not { } expiration)
        {
            until = long.MaxValue;
        }
        else
        {
            // ExpiresWithin is strict, so the bounds are the first ticks at which the period has begun.
            var advisoryStart = (expiration - AdvisoryWindow).UtcTicks + 1;
            var mandatoryStart = Math.Max((expiration - MandatoryWindow).UtcTicks + 1, _shortLeaseUntil.UtcTicks);
            var advisoryEnd = _flight is null ? Math.Min(_nextAdvisoryFetch.UtcTicks, mandatoryStart) : mandatoryStart;
            until = Math.Max(advisoryStart, advisoryEnd);
        }

        // One object, so that the fast path never pairs credentials with the window of others.
        Volatile.Write(ref _serving, new Serving(current, until));
    }

    private async ValueTask<CredentialsOutcome> GetSlowAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        AwsCredentials? current;
        bool mandatory;
        bool startsFlight;
        TaskCompletionSource<FetchResult> flight;
        lock (_gate)
        {
            current = _current;
            if (current is not null && !ExpiresWithin(current, now, AdvisoryWindow))
            {
                // Another caller finished a refresh after this one looked.
                return CredentialsOutcome.Found(current);
            }

            mandatory = IsMandatory(current, now);
            if (!mandatory && now < _nextAdvisoryFetch)
            {
                return CredentialsOutcome.Found(current!);
            }

            startsFlight = _flight is null;
            if (startsFlight)
            {
                _flight = new TaskCompletionSource<FetchResult>(TaskCreationOptions.RunContinuationsAsynchronously);
                PublishServing();
            }

            flight = _flight!;
        }

        if (startsFlight)
        {
            // Started outside the lock. RunFlightAsync completes the flight in every case, so waiting for it cannot hang.
            _ = RunFlightAsync(flight);
        }

        if (!mandatory)
        {
            return CredentialsOutcome.Found(current!);
        }

        var result = await flight.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        if (result.Error is { } error)
        {
            ExceptionDispatchInfo.Throw(error);
        }

        return current is null || result.Outcome.Credentials is not null
            ? result.Outcome
            : throw new CredentialsUnavailableException($"Refreshing the credentials from the {_source} failed: {result.Outcome.Reason}.");
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Whatever the fetch throws is handed to the callers that wait for it, and the flight must complete in any case.")]
    private async Task RunFlightAsync(TaskCompletionSource<FetchResult> flight)
    {
        FetchResult result;
        try
        {
            result = Accept(await _fetch().ConfigureAwait(false));
        }
        catch (Exception exception)
        {
            result = new FetchResult(default, exception);
        }

        try
        {
            var fresh = result.Outcome.Credentials;
            bool hadCredentials;
            bool mandatory;
            lock (_gate)
            {
                // The period is judged now and not when the fetch started: a fetch of the advisory period that ends in the mandatory one
                // has callers waiting for it, and they get the failure.
                var now = _timeProvider.GetUtcNow();
                var current = _current;
                hadCredentials = _everFetched;
                mandatory = IsMandatory(current, now);
                if (fresh is not null)
                {
                    // Credentials that are in the advisory period as they arrive, such as a session of the 15 minutes that AssumeRole allows at
                    // least, would otherwise start the next fetch with the next call, and keep a fetch running for as long as there are calls.
                    _current = fresh;
                    _everFetched = true;
                    _nextAdvisoryFetch = now + AdvisoryRetryInterval;
                    _shortLeaseUntil = fresh.Expiration is { } expiration && expiration - now < MandatoryWindow
                        ? expiration - TimeSpan.FromTicks(Math.Min(ShortLeaseMargin.Ticks, (expiration - now).Ticks / 2))
                        : DateTimeOffset.MinValue;
                }
                else if (!mandatory)
                {
                    _nextAdvisoryFetch = now + AdvisoryRetryInterval;
                }

                _flight = null;
                PublishServing();
            }

            // Failing to get the very first credentials is reported to the caller, not logged.
            if (hadCredentials && fresh is null)
            {
                LogFailure(result, mandatory);
            }
        }
        finally
        {
            flight.SetResult(result);
        }
    }

    // A source that hands out credentials that are already expired has a clock problem, or is stuck. It does apply, so the chain must not move on.
    private FetchResult Accept(CredentialsOutcome outcome) =>
        outcome.Credentials?.Expiration is { } expiration && expiration < _timeProvider.GetUtcNow()
            ? new FetchResult(CredentialsOutcome.Broken("it returned credentials that are already expired (check the system clock)"), null)
            : new FetchResult(outcome, null);

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A logger that throws must not fail the flight: nobody observes it, and the callers that wait for it need its result.")]
    private void LogFailure(FetchResult result, bool mandatory)
    {
        try
        {
            // The reasons are sentences without the final period; the message of an exception may have one.
            var reason = (result.Error?.Message ?? result.Outcome.Reason!).TrimEnd('.');
            if (mandatory)
            {
                CredentialsLog.MandatoryRefreshFailed(_logger, result.Error, _source, reason);
            }
            else
            {
                CredentialsLog.AdvisoryRefreshFailed(_logger, result.Error, _source, reason);
            }
        }
        catch (Exception)
        {
            // Nothing to do: the failure of the refresh is reported to the callers that wait for it, and this is only the log of it.
        }
    }

    private sealed record Serving(AwsCredentials Credentials, long UntilTicks);

    // Outcome means nothing when Error is set.
    private sealed record FetchResult(CredentialsOutcome Outcome, Exception? Error);
}
