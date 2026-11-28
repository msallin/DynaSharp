using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace DynaSharp.Coordination;

/// <summary>
/// Spans and metrics of the locks, under the activity source and the meter named <c>DynaSharp</c> that the client reports to, so that one subscription
/// covers both. A span of a lock is the parent of the spans of the requests it sends. Without a listener a lock starts no span and builds none of its
/// tags, and a measurement costs the check inside the counter. The name of a lock is on spans and logs, not on metrics, so that
/// it adds no dimension to a metric.
/// </summary>
internal static class CoordinationTelemetry
{
    public const string Source = "DynaSharp";

    public const string TryAcquireSpan = "Lock.TryAcquire";
    public const string AcquireSpan = "Lock.Acquire";
    public const string RenewSpan = "Lock.Renew";
    public const string ReleaseSpan = "Lock.Release";

    public const string AcquisitionsMetric = "dynasharp.lock.acquisitions";
    public const string RenewalsMetric = "dynasharp.lock.renewals";
    public const string LossesMetric = "dynasharp.lock.losses";
    public const string ContentionRetriesMetric = "dynasharp.lock.contention_retries";
    public const string WakeupsMetric = "dynasharp.lock.wakeups";

    public const string DbSystemName = "db.system.name";
    public const string DbSystemNameValue = "aws.dynamodb";
    public const string DbCollectionName = "db.collection.name";
    public const string ErrorType = "error.type";
    public const string LockName = "dynasharp.lock.name";
    public const string Acquired = "dynasharp.lock.acquired";
    public const string TakeOver = "dynasharp.lock.takeover";
    public const string FencingToken = "dynasharp.lock.fencing_token";
    public const string LossReason = "dynasharp.lock.loss_reason";
    public const string WakeupCount = "dynasharp.lock.wakeup_count";

    /// <summary>The <c>error.type</c> of a <see cref="TimeoutException"/>, the one the client reports.</summary>
    public const string TimeoutErrorType = "timeout";

    /// <summary>The source of the spans of the locks, which a <see cref="LockTable"/> uses unless a test gives it another.</summary>
    public static readonly ActivitySource ActivitySource = new(Source);

    private static readonly Meter Meter = new(Source);

    private static readonly Counter<long> Acquisitions = Meter.CreateCounter<long>(
        AcquisitionsMetric,
        unit: "{lease}",
        description: "Number of leases a LockTable acquired, also by taking over a lock whose holder stopped renewing it.");

    private static readonly Counter<long> Renewals = Meter.CreateCounter<long>(
        RenewalsMetric,
        unit: "{renewal}",
        description: "Number of renewals of leases, by the heartbeat or by RenewAsync, with error.type on the failed ones.");

    private static readonly Counter<long> Losses = Meter.CreateCounter<long>(
        LossesMetric,
        unit: "{lease}",
        description: "Number of leases lost before they were released: taken over, deleted, run out, or the table gone.");

    private static readonly Counter<long> ContentionRetries = Meter.CreateCounter<long>(
        ContentionRetriesMetric,
        unit: "{retry}",
        description: "Number of times RunAsLeaderAsync contended again after an acquire failed with a transient error, with error.type.");

    private static readonly Counter<long> Wakeups = Meter.CreateCounter<long>(
        WakeupsMetric,
        unit: "{wakeup}",
        description: "Number of times a lease released in this process woke an acquire of the same LockTable that waited for the lock, before its next poll.");

    /// <summary>Starts the span of an operation on a lock.</summary>
    /// <param name="source">The source of the span.</param>
    /// <param name="name">The name of the span.</param>
    /// <param name="table">The table of the lock.</param>
    /// <param name="lockName">The name of the lock.</param>
    /// <param name="link">The span this one links to, such as the acquire of a lease, or none.</param>
    /// <returns>The span, or <see langword="null"/> without a listener. Its parent is the current span, if there is one.</returns>
    public static Activity? Start(ActivitySource source, string name, string table, string lockName, ActivityContext link = default) =>
        source.HasListeners()
            ? source.StartActivity(name, ActivityKind.Internal, default(ActivityContext), [new(DbSystemName, DbSystemNameValue), new(DbCollectionName, table), new(LockName, lockName)], LinksTo(link))
            : null;

    /// <summary>Gets the context of a span, to link to it later.</summary>
    /// <param name="activity">The span, or <see langword="null"/>.</param>
    /// <returns>Its context, or the default for none.</returns>
    public static ActivityContext ContextOf(Activity? activity) => activity?.Context ?? default;

    /// <summary>Gets the links of a span to another one.</summary>
    /// <param name="context">The context of the other span, or the default for none.</param>
    /// <returns>The links, or <see langword="null"/> for none.</returns>
    public static ActivityLink[]? LinksTo(ActivityContext context) => context == default ? null : [new ActivityLink(context)];

    /// <summary>Records the outcome of an acquire on its span and in the metrics.</summary>
    /// <param name="activity">The span.</param>
    /// <param name="lease">The lease, or <see langword="null"/> if the lock is held.</param>
    /// <param name="takeOver">Whether the lease was taken over from a holder that stopped renewing.</param>
    public static void Acquire(Activity? activity, Lease? lease, bool takeOver)
    {
        activity?.SetTag(Acquired, lease is not null);
        if (lease is null)
        {
            return;
        }

        activity?.SetTag(TakeOver, takeOver);
        activity?.SetTag(FencingToken, lease.FencingToken);
        Acquisitions.Add(1, new(DbCollectionName, lease.Locks.Table.Name), new(TakeOver, takeOver));
    }

    /// <summary>Records a renewal in the metrics.</summary>
    /// <param name="lease">The lease.</param>
    /// <param name="errorType">The error, or <see langword="null"/> for a renewal that succeeded.</param>
    public static void Renew(Lease lease, string? errorType)
    {
        if (errorType is null)
        {
            Renewals.Add(1, new KeyValuePair<string, object?>(DbCollectionName, lease.Locks.Table.Name));
        }
        else
        {
            Renewals.Add(1, new(DbCollectionName, lease.Locks.Table.Name), new(ErrorType, errorType));
        }
    }

    /// <summary>Records the loss of a lease in the metrics.</summary>
    /// <param name="lease">The lease.</param>
    /// <param name="reason">Why it was lost.</param>
    public static void Lose(Lease lease, string reason)
    {
        Losses.Add(1, new(DbCollectionName, lease.Locks.Table.Name), new(LossReason, reason));
    }

    /// <summary>Counts a release in this process that woke a waiting acquire, and sets how many did on its span.</summary>
    /// <param name="activity">The span of the acquire, or <see langword="null"/>.</param>
    /// <param name="table">The table of the locks.</param>
    /// <param name="wakeups">How many releases woke this acquire so far.</param>
    public static void Wake(Activity? activity, string table, int wakeups)
    {
        activity?.SetTag(WakeupCount, wakeups);
        Wakeups.Add(1, new KeyValuePair<string, object?>(DbCollectionName, table));
    }

    /// <summary>Records that an election contends again after a transient failure of an acquire, each time, also while its log is quiet.</summary>
    /// <param name="table">The table of the lock.</param>
    /// <param name="errorType">The error.</param>
    public static void ContentionRetry(string table, string errorType)
    {
        ContentionRetries.Add(1, new(DbCollectionName, table), new(ErrorType, errorType));
    }

    /// <summary>Marks a span as failed, with the error code of DynamoDB or the type of the exception, never the message.</summary>
    /// <param name="activity">The span.</param>
    /// <param name="exception">The exception.</param>
    public static void Fail(Activity? activity, Exception exception)
    {
        if (activity is not null)
        {
            activity.SetTag(ErrorType, ErrorTypeOf(exception));
            activity.SetStatus(ActivityStatusCode.Error);
        }
    }

    /// <summary>
    /// Gets what <c>error.type</c> says about an exception, as the client tags its own spans under the same source: the code DynamoDB sent, <c>timeout</c>, or the name of the type.
    /// </summary>
    /// <param name="exception">The exception.</param>
    /// <returns>The error type.</returns>
    public static string ErrorTypeOf(Exception exception) => exception switch
    {
        DynamoDbException dynamo => dynamo.ErrorCode,
        TimeoutException => TimeoutErrorType,
        _ => exception.GetType().ToString(),
    };
}
