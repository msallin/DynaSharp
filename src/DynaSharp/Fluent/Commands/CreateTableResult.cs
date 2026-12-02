using DynaSharp.Requests;

namespace DynaSharp;

/// <summary>
/// What a <see cref="CreateTableCommand"/> returns: the table, and what this call changed about it. A program that creates its table at every start learns here whether this start
/// created it, turned time to live on or turned the stream on, for a log line or a metric, without a call of its own.
/// </summary>
public sealed class CreateTableResult
{
    internal CreateTableResult(TableDescription table, bool created, bool timeToLiveEnabled, bool streamEnabled, IReadOnlyList<TableDrift> drift)
    {
        Table = table;
        Created = created;
        TimeToLiveEnabled = timeToLiveEnabled;
        StreamEnabled = streamEnabled;
        Drift = drift;
    }

    /// <summary>
    /// Gets the description of the table: the one <c>CreateTable</c> answered, the active one after a wait, or, with <see cref="CreateTableCommand.IfNotExists"/>, the one the first look found, unless the command
    /// turned the stream on, which makes it the active one after that. Time to live is no part of it, because <c>DescribeTable</c> does not report it.
    /// </summary>
    public TableDescription Table { get; }

    /// <summary>
    /// Gets a value indicating whether the <c>CreateTable</c> of this call created the table. It is <see langword="false"/> when <see cref="CreateTableCommand.IfNotExists"/> found it, at the first look or after a
    /// <see cref="ResourceInUseException"/> because another process created it first. A retry of a create whose response was lost is such a case too: the table may be this call's, and nothing tells the two apart.
    /// Without <see cref="CreateTableCommand.IfNotExists"/> a call that returns created the table, so this is <see langword="true"/>.
    /// </summary>
    public bool Created { get; }

    /// <summary>
    /// Gets a value indicating whether this call turned time to live on, with an <c>UpdateTimeToLive</c> that DynamoDB accepted: on a table it created, or on one it found without it. DynamoDB may still report
    /// <c>ENABLING</c> then. It is <see langword="false"/> without <see cref="CreateTableCommand.TimeToLive(string)"/>, when time to live was <c>ENABLED</c> or <c>ENABLING</c> on that attribute already, and when
    /// another instance of the program turned it on first, which DynamoDB answers with a <see cref="ValidationException"/> that the command takes for success. A retry of an update whose response was lost is
    /// such a case too: time to live may be this call's, and nothing tells the two apart.
    /// </summary>
    public bool TimeToLiveEnabled { get; }

    /// <summary>
    /// Gets a value indicating whether this call turned the stream of <see cref="CreateTableCommand.Stream"/> on, with an <c>UpdateTable</c> that DynamoDB accepted, on a table <see cref="CreateTableCommand.IfNotExists"/>
    /// found without one. It is <see langword="false"/> without <see cref="CreateTableCommand.Stream"/>, for a table this call created, whose create carried the stream, when the stream was on already, and when
    /// another instance of the program turned it on first, which the command takes for success. A retry of an update whose response was lost is such a case too: the stream may be this call's, and nothing tells
    /// the two apart.
    /// </summary>
    public bool StreamEnabled { get; }

    /// <summary>
    /// Gets how a table that <see cref="CreateTableCommand.IfNotExists"/> found differs from what the command declares, in ways that let part of the code work: an index the entities declare that the table lacks or has
    /// with other keys, time to live on another attribute than the one asked for, and a stream of another view than <see cref="CreateTableCommand.Stream"/>. The command changes none of it, and logs it once as a warning
    /// (event 14), or throws a <see cref="TableDriftException"/> in its place with <see cref="CreateTableCommand.FailOnDrift"/>. It is empty for a table this call created, and when nothing differs.
    /// </summary>
    /// <remarks>
    /// What the table has beyond the command is no drift, since other code may use it: another index, another attribute, time to live or a stream the command does not ask for. A key that differs is no drift either:
    /// <see cref="CreateTableCommand.SendAsync"/> throws an <see cref="InvalidOperationException"/> for it. <see cref="CreateTableCommand.IfNotExists"/> says what is compared.
    /// </remarks>
    public IReadOnlyList<TableDrift> Drift { get; }
}
