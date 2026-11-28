using System.Runtime.CompilerServices;
using DynaSharp.Mapping;
using DynaSharp.Requests;

namespace DynaSharp.Streams;

/// <summary>Reads the stream of a table, which <c>DescribeTable</c> names, so the caller needs no ARN.</summary>
public static class TableStreamExtensions
{
    /// <summary>
    /// Reads every shard of the stream the table has now, as <see cref="DynamoDbStreamsClient.ReadStreamAsync"/> does: <c>orders.ReadStreamAsync(streams, ShardIteratorType.Latest, cancellationToken: ct)</c>.
    /// </summary>
    /// <typeparam name="T">How the table reads its items, which does not change the records: an image is an <see cref="Item"/>.</typeparam>
    /// <param name="table">The table, whose client describes it.</param>
    /// <param name="streams">The client the stream is read with, for the same account and region as the client of the table.</param>
    /// <param name="shardIteratorType">Where reading starts, see <see cref="ReadStreamRequest.ShardIteratorType"/>.</param>
    /// <param name="emptyPageDelay">The wait after an empty page, see <see cref="ReadStreamRequest.EmptyPageDelay"/>, or <see langword="null"/> for its default of one second.</param>
    /// <param name="onJoined">What is called once the reading holds a position in every shard it starts with, see <see cref="ReadStreamRequest.OnJoined"/>, or <see langword="null"/>.</param>
    /// <param name="onGap">What is called with the id of a shard when the reading may have skipped records of it, so the caller can reload what it keeps, see <see cref="ReadStreamRequest.OnGap"/>, or <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the reading. A token given to <c>WithCancellation</c> works too.</param>
    /// <returns>The records of all shards, as <see cref="DynamoDbStreamsClient.ReadStreamAsync"/> returns them.</returns>
    /// <remarks>
    /// <para>
    /// Each enumeration starts with <c>DescribeTable</c> through <see cref="Table{T}.Client"/>, and reads the stream that <see cref="TableDescription.LatestStreamArn"/> names then.
    /// A stream that is switched off and on again is a new stream with a new ARN, so an enumeration that starts after that reads the new one; one that runs reads its stream
    /// until that ends. The table takes <c>dynamodb:DescribeTable</c> for this, besides the permissions of the stream.
    /// </para>
    /// <para>
    /// The view of the stream is not checked: with <see cref="StreamViewType.KeysOnly"/> a record has no image, and <see cref="Table{T}.DescribeTableAsync(CancellationToken)"/> tells the view,
    /// <see cref="StreamSpecification.StreamViewType"/>. Arguments are checked at the call, and nothing is requested until the first record is asked for.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="table"/> or <paramref name="streams"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="shardIteratorType"/> is neither <see cref="ShardIteratorType.TrimHorizon"/> nor <see cref="ShardIteratorType.Latest"/>, or <paramref name="emptyPageDelay"/> is
    /// negative or 15 minutes or more.
    /// </exception>
    /// <exception cref="StreamUnavailableException">
    /// The table has no enabled stream: <see cref="StreamSpecification.StreamEnabled"/> is not <see langword="true"/>, or no stream is named (raised while reading).
    /// </exception>
    /// <exception cref="ResourceNotFoundException">The table does not exist (raised while reading), or what <see cref="DynamoDbStreamsClient.ReadStreamAsync"/> throws it for.</exception>
    /// <exception cref="DynamoDbException">
    /// <c>DescribeTable</c> fails, or the reading of the stream does, with what <see cref="DynamoDbStreamsClient.ReadStreamAsync"/> throws, <see cref="TrimmedDataAccessException"/> among it.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static IAsyncEnumerable<ShardChangeRecord> ReadStreamAsync<T>(
        this Table<T> table,
        DynamoDbStreamsClient streams,
        ShardIteratorType shardIteratorType,
        TimeSpan? emptyPageDelay = null,
        Action? onJoined = null,
        Action<string>? onGap = null,
        CancellationToken cancellationToken = default)
        where T : IDynamoDbDocument<T>
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(streams);
        return ReadAsync(table, streams, Check(shardIteratorType, emptyPageDelay, onJoined, onGap), cancellationToken);
    }

    /// <summary>
    /// Reads the changes of the entity of the table from its stream, typed: <c>shop.Of&lt;Order&gt;().ReadChangesAsync(streams, ShardIteratorType.Latest, cancellationToken: ct)</c>
    /// gives a <see cref="Change{T}"/> per change of an order, and skips the other entities of the table.
    /// </summary>
    /// <typeparam name="T">The entity. One without a discriminator takes every change, as <see cref="ChangeRecord.As{T}"/> does.</typeparam>
    /// <param name="table">The table, whose client describes it.</param>
    /// <param name="streams">The client the stream is read with, for the same account and region as the client of the table.</param>
    /// <param name="shardIteratorType">Where reading starts, see <see cref="ReadStreamRequest.ShardIteratorType"/>.</param>
    /// <param name="emptyPageDelay">The wait after an empty page, see <see cref="ReadStreamRequest.EmptyPageDelay"/>, or <see langword="null"/> for its default of one second.</param>
    /// <param name="onJoined">What is called once the reading holds a position in every shard it starts with, see <see cref="ReadStreamRequest.OnJoined"/>, or <see langword="null"/>.</param>
    /// <param name="onMappingFailure">
    /// Called when an image has the discriminator of a type of the read but cannot be read as it; the change is then skipped, and counted in
    /// <c>dynasharp.client.operation.skipped_items</c>. <see langword="null"/>, the default, ends the read with the <see cref="DynamoDbMappingException"/> instead. Log
    /// <see cref="ShardChangeRecord.ShardId"/>, <see cref="ShardChangeRecord.SequenceNumber"/> and <see cref="ChangeRecord.EventName"/>, not the record: it holds the values of the item.
    /// </param>
    /// <param name="onGap">What is called with the id of a shard when the reading may have skipped records of it, so the caller can reload what it keeps, see <see cref="ReadStreamRequest.OnGap"/>, or <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the reading. A token given to <c>WithCancellation</c> works too.</param>
    /// <returns>The changes of the entity, in the order <see cref="DynamoDbStreamsClient.ReadStreamAsync"/> returns their records.</returns>
    /// <remarks>
    /// <para>
    /// <b>The view must be <see cref="StreamViewType.NewAndOldImages"/>.</b> The read is that of <see cref="ReadStreamAsync{T}"/>, with its <c>DescribeTable</c> at the start of each
    /// enumeration, and it also checks the view there: without the old image a removal could not be typed and would be missed without a word, and without the new image an insert would.
    /// Another view throws <see cref="StreamUnavailableException"/>; <see cref="ChangeRecord.As{T}"/> types what a record of any view has.
    /// </para>
    /// <para>
    /// <b>Every change is read.</b> A stream cannot be filtered at its source, so every change of the table is read and typed here, from the discriminator of its images, and a change of no
    /// type of the read is skipped. An item whose type changed at its key gives two changes, the removal of the old type, then the insert of the new one, each when its type is read.
    /// Arguments are checked at the call, and nothing is requested until the first change is asked for.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="table"/> or <paramref name="streams"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="shardIteratorType"/> is neither <see cref="ShardIteratorType.TrimHorizon"/> nor <see cref="ShardIteratorType.Latest"/>, or <paramref name="emptyPageDelay"/> is
    /// negative or 15 minutes or more.
    /// </exception>
    /// <exception cref="StreamUnavailableException">
    /// The table has no enabled stream, or its view is not <see cref="StreamViewType.NewAndOldImages"/> (raised while reading).
    /// </exception>
    /// <exception cref="DynamoDbMappingException">An image of a type cannot be read as it and <paramref name="onMappingFailure"/> is <see langword="null"/> (raised while reading).</exception>
    /// <exception cref="ResourceNotFoundException">The table does not exist (raised while reading), or what <see cref="DynamoDbStreamsClient.ReadStreamAsync"/> throws it for.</exception>
    /// <exception cref="DynamoDbException">
    /// <c>DescribeTable</c> fails, or the reading of the stream does, with what <see cref="DynamoDbStreamsClient.ReadStreamAsync"/> throws, <see cref="TrimmedDataAccessException"/> among it.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static IAsyncEnumerable<Change<T>> ReadChangesAsync<T>(
        this Table<T> table,
        DynamoDbStreamsClient streams,
        ShardIteratorType shardIteratorType,
        TimeSpan? emptyPageDelay = null,
        Action? onJoined = null,
        Action<DynamoDbMappingException, ShardChangeRecord>? onMappingFailure = null,
        Action<string>? onGap = null,
        CancellationToken cancellationToken = default)
        where T : IDynamoDbEntity<T> =>
        StartChanges<T, Change<T>, Change<T>>(table, streams, shardIteratorType, emptyPageDelay, onJoined, onMappingFailure, onGap, cancellationToken);

    internal static IAsyncEnumerable<TOut> StartChanges<TTable, TTypes, TOut>(
        Table<TTable> table,
        DynamoDbStreamsClient streams,
        ShardIteratorType shardIteratorType,
        TimeSpan? emptyPageDelay,
        Action? onJoined,
        Action<DynamoDbMappingException, ShardChangeRecord>? onMappingFailure,
        Action<string>? onGap,
        CancellationToken cancellationToken)
        where TTable : IDynamoDbDocument<TTable>
        where TTypes : IChangeTypes<TOut>
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(streams);
        var request = Check(shardIteratorType, emptyPageDelay, onJoined, onGap);

        // A skipped change counts once the callback has had it, as a skipped item of a query does. One delegate per call, none per record.
        Action<DynamoDbMappingException, ShardChangeRecord>? skip = null;
        if (onMappingFailure is not null)
        {
            skip = (failure, change) =>
            {
                onMappingFailure(failure, change);
                streams.CountSkippedItem(table.Name);
            };
        }

        return ReadTypedAsync<TTable, TTypes, TOut>(table, streams, request, skip, cancellationToken);
    }

    // An iterator, so that the table is described, and its stream checked, at the first MoveNextAsync and not at the call.
    private static async IAsyncEnumerable<ShardChangeRecord> ReadAsync<T>(
        Table<T> table,
        DynamoDbStreamsClient streams,
        ReadStreamRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken)
        where T : IDynamoDbDocument<T>
    {
        var streamArn = await StreamArnAsync(table, typed: false, cancellationToken).ConfigureAwait(false);
        await foreach (var change in streams.ReadStreamAsync(request with { StreamArn = streamArn }, cancellationToken).ConfigureAwait(false))
        {
            yield return change;
        }
    }

    // The ARN of the stream of the table, which a read needs enabled, and a typed read with both images.
    private static async Task<string> StreamArnAsync<T>(Table<T> table, bool typed, CancellationToken cancellationToken)
        where T : IDynamoDbDocument<T>
    {
        var description = await table.DescribeTableAsync(cancellationToken).ConfigureAwait(false);

        // LatestStreamArn stays after the stream was switched off, so the specification tells whether it is on.
        if (description.StreamSpecification?.StreamEnabled != true || description.LatestStreamArn is not { } streamArn)
        {
            throw new StreamUnavailableException(
                $"The table {table.Name} has no enabled stream. Turn one on with Stream(...) of CreateTable(), or with StreamSpecification of UpdateTableAsync.",
                table.Name,
                viewType: null,
                typed ? StreamViewType.NewAndOldImages : null);
        }

        if (typed && description.StreamSpecification.StreamViewType != StreamViewType.NewAndOldImages)
        {
            throw new StreamUnavailableException(
                $"The stream of the table {table.Name} has the view {description.StreamSpecification.StreamViewType}, and a typed read needs NewAndOldImages: without the old image " +
                "a removal has nothing to be typed by, and without the new image an insert has not. Read the records with ReadStreamAsync, or switch the stream to NewAndOldImages, which starts a new stream.",
                table.Name,
                description.StreamSpecification.StreamViewType,
                StreamViewType.NewAndOldImages);
        }

        return streamArn;
    }

    private static ReadStreamRequest Check(ShardIteratorType shardIteratorType, TimeSpan? emptyPageDelay, Action? onJoined, Action<string>? onGap)
    {
        // The ARN comes with the first record; the rest is checked now, as the client checks a request.
        var request = new ReadStreamRequest { StreamArn = string.Empty, ShardIteratorType = shardIteratorType, OnJoined = onJoined, OnGap = onGap };
        if (emptyPageDelay is { } delay)
        {
            request = request with { EmptyPageDelay = delay };
        }

        DynamoDbStreamsClient.CheckStreamRequest(request);
        return request;
    }

    private static async IAsyncEnumerable<TOut> ReadTypedAsync<TTable, TTypes, TOut>(
        Table<TTable> table,
        DynamoDbStreamsClient streams,
        ReadStreamRequest request,
        Action<DynamoDbMappingException, ShardChangeRecord>? skip,
        [EnumeratorCancellation] CancellationToken cancellationToken)
        where TTable : IDynamoDbDocument<TTable>
        where TTypes : IChangeTypes<TOut>
    {
        var streamArn = await StreamArnAsync(table, typed: true, cancellationToken).ConfigureAwait(false);
        await foreach (var change in streams.ReadStreamAsync(request with { StreamArn = streamArn }, cancellationToken).ConfigureAwait(false))
        {
            var count = ChangeTyping.Split<TTypes, TOut>(change, skip, out var first, out var second);
            if (count > 0)
            {
                yield return first;
            }

            if (count > 1)
            {
                yield return second;
            }
        }
    }
}
