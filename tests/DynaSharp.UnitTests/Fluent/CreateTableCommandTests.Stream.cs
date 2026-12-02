using DynaSharp.Requests;
using DynaSharp.Testing;
using DynaSharp.UnitTests.Operations;
using DynaSharp.UnitTests.Telemetry;
using static DynaSharp.UnitTests.Http.RetryTestSupport;

namespace DynaSharp.UnitTests.Fluent;

// Stream() over a table that IfNotExists() finds: a stream that is off is turned on with UpdateTable, which needs an active table, and another view is drift.
public sealed partial class CreateTableCommandTests
{
    private const string PartitionKey = """
        "KeySchema":[{"AttributeName":"pk","KeyType":"HASH"}]
        """;

    private const string KeysOnlyStream = """
        "StreamSpecification":{"StreamEnabled":true,"StreamViewType":"KEYS_ONLY"},"LatestStreamArn":"arn:aws:dynamodb:eu-central-1:123456789012:table/Shop/stream/2026-12-02T00:00:00.000"
        """;

    private const string NewImageStream = """
        "StreamSpecification":{"StreamEnabled":true,"StreamViewType":"NEW_IMAGE"}
        """;

    private const string OtherView = "The table Shop has a stream of NewImage, and the command asks for one of KeysOnly. "
        + "A table has one stream, and another view ends it and starts one with a new ARN, which other code may read: turn it off and on again with UpdateTable when nothing reads it.";

    [Test]
    [Arguments("")]
    [Arguments(""","StreamSpecification":{"StreamEnabled":false}""")]
    public async Task SendAsync_StreamAndIfNotExistsOverATableWithoutOne_TurnsItOnAndWaits(string stream)
    {
        // Arrange (DynamoDB answers the update UPDATING, and the look after shows the new stream on an active table)
        using var handler = new StubHandler();
        handler.Enqueue(StubResponse.Json(Found("ACTIVE", PartitionKey + stream)));
        handler.Enqueue(StubResponse.Json(StreamUpdated("UPDATING")));
        handler.Enqueue(StubResponse.Json(Found("ACTIVE", $"{PartitionKey},{KeysOnlyStream}")));
        using var client = TestClient.Create(handler, new ManualTimeProvider());

        // Act
        var result = await client.Table("Shop", "pk").CreateTable().Stream(StreamViewType.KeysOnly).IfNotExists().SendAsync();

        // Assert
        await Assert.That((Operations(handler), result.Created, result.StreamEnabled, result.Drift.Count, result.Table.TableStatus, result.Table.LatestStreamArn))
            .IsEqualTo(("DescribeTable,UpdateTable,DescribeTable", false, true, 0, TableStatus.Active, (string?)"arn:aws:dynamodb:eu-central-1:123456789012:table/Shop/stream/2026-12-02T00:00:00.000"));
    }

    [Test]
    public async Task SendAsync_StreamAndIfNotExistsOverATableWithoutOne_SendsUpdateTableWithTheStreamAlone()
    {
        // Arrange
        using var handler = new StubHandler();
        handler.Enqueue(StubResponse.Json(Found("ACTIVE", PartitionKey)));
        handler.Enqueue(StubResponse.Json(StreamUpdated("ACTIVE")));
        using var client = TestClient.Create(handler, new ManualTimeProvider());

        // Act
        await client.Table("Shop", "pk").CreateTable().Stream(StreamViewType.NewAndOldImages).IfNotExists().SendAsync();

        // Assert
        const string Expected = """{"TableName": "Shop", "StreamSpecification": {"StreamEnabled": true, "StreamViewType": "NEW_AND_OLD_IMAGES"}}""";
        await Assert.That(JsonComparer.Differences(Expected, handler.Requests[1].BodyText)).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task SendAsync_StreamAndIfNotExistsOverAStreamOfAnotherView_ReportsItAndSendsNoUpdateTable()
    {
        // Arrange (another view ends the stream and starts one with a new ARN, which is not this command's to decide)
        using var handler = new StubHandler();
        handler.Enqueue(StubResponse.Json(Found("ACTIVE", $"{PartitionKey},{NewImageStream}")));
        using var client = TestClient.Create(handler);

        // Act
        var result = await client.Table("Shop", "pk").CreateTable().Stream(StreamViewType.KeysOnly).IfNotExists().SendAsync();

        // Assert
        await Assert.That((Operations(handler), result.StreamEnabled, result.Drift.Single()))
            .IsEqualTo(("DescribeTable", false, new TableDrift(TableDriftKind.StreamDiffers, null, OtherView)));
    }

    [Test]
    public async Task SendAsync_StreamAndIfNotExistsOverThatStream_SendsOnlyTheLook()
    {
        // Arrange (what a program that creates its table at every start sees from the second start on)
        using var handler = new StubHandler(_ => StubResponse.Json(Found("ACTIVE", $"{PartitionKey},{KeysOnlyStream}")));
        using var client = TestClient.Create(handler);

        // Act
        var result = await client.Table("Shop", "pk").CreateTable().Stream(StreamViewType.KeysOnly).IfNotExists().SendAsync();

        // Assert
        await Assert.That((Operations(handler), result.StreamEnabled)).IsEqualTo(("DescribeTable", false));
    }

    [Test]
    public async Task SendAsync_StreamUpdateAnsweredActive_WaitsNoFurther()
    {
        // Arrange (DynamoDB Local and the fake answer the update with an active table)
        using var handler = new StubHandler();
        handler.Enqueue(StubResponse.Json(Found("ACTIVE", PartitionKey)));
        handler.Enqueue(StubResponse.Json(StreamUpdated("ACTIVE")));
        using var client = TestClient.Create(handler, new ManualTimeProvider());

        // Act
        var result = await client.Table("Shop", "pk").CreateTable().Stream(StreamViewType.KeysOnly).IfNotExists().SendAsync();

        // Assert
        await Assert.That((Operations(handler), result.StreamEnabled, result.Table.StreamSpecification?.StreamViewType))
            .IsEqualTo(("DescribeTable,UpdateTable", true, (StreamViewType?)StreamViewType.KeysOnly));
    }

    [Test]
    public async Task SendAsync_StreamUpdateWithAResponseWithoutADescription_WaitsAndReturnsWhatTheWaitFound()
    {
        // Arrange
        using var handler = new StubHandler();
        handler.Enqueue(StubResponse.Json(Found("ACTIVE", PartitionKey)));
        handler.Enqueue(StubResponse.Json("{}"));
        handler.Enqueue(StubResponse.Json(Found("ACTIVE", $"{PartitionKey},{KeysOnlyStream}")));
        using var client = TestClient.Create(handler, new ManualTimeProvider());

        // Act
        var result = await client.Table("Shop", "pk").CreateTable().Stream(StreamViewType.KeysOnly).IfNotExists().SendAsync();

        // Assert
        await Assert.That((Operations(handler), result.Table.TableStatus)).IsEqualTo(("DescribeTable,UpdateTable,DescribeTable", TableStatus.Active));
    }

    [Test]
    public async Task SendAsync_StreamOnAFoundTableThatIsNotActive_WaitsFirst()
    {
        // Arrange (DynamoDB takes UpdateTable on an active table only)
        var time = new ManualTimeProvider();
        using var handler = new StubHandler();
        handler.Enqueue(StubResponse.Json(Found("CREATING", PartitionKey)));
        handler.Enqueue(StubResponse.Json(Found("CREATING", PartitionKey)));
        handler.Enqueue(StubResponse.Json(Found("ACTIVE", PartitionKey)));
        handler.Enqueue(StubResponse.Json(StreamUpdated("ACTIVE")));
        using var client = TestClient.Create(handler, time);

        // Act
        var sending = client.Table("Shop", "pk").CreateTable().Stream(StreamViewType.KeysOnly).IfNotExists().SendAsync().AsTask();
        await AdvanceThroughDelaysAsync(sending, time, Forever);

        // Assert
        await Assert.That(((await sending).StreamEnabled, Operations(handler))).IsEqualTo((true, "DescribeTable,DescribeTable,DescribeTable,UpdateTable"));
    }

    [Test]
    [Arguments("ValidationException", "Table already has an enabled stream: TableName: Shop")]
    [Arguments("ResourceInUseException", "Attempt to change a resource which is still in use: Table is being updated: Shop")]
    public async Task SendAsync_StreamUpdateThatAnotherInstanceSentFirst_IsSuccess(string code, string message)
    {
        // Arrange (instances of a program start together, both find the stream off, and the look after the refusal finds the change of the other one under way)
        using var handler = new StubHandler();
        handler.Enqueue(StubResponse.Json(Found("ACTIVE", PartitionKey)));
        handler.Enqueue(StubResponse.DynamoDbError(code, message));
        handler.Enqueue(StubResponse.Json(Found("UPDATING", $"{PartitionKey},{KeysOnlyStream}")));
        handler.Enqueue(StubResponse.Json(Found("ACTIVE", $"{PartitionKey},{KeysOnlyStream}")));
        using var client = TestClient.Create(handler, new ManualTimeProvider());

        // Act
        var result = await client.Table("Shop", "pk").CreateTable().Stream(StreamViewType.KeysOnly).IfNotExists().SendAsync();

        // Assert
        await Assert.That((result.StreamEnabled, result.Drift.Count, result.Table.TableStatus, Operations(handler)))
            .IsEqualTo((false, 0, TableStatus.Active, "DescribeTable,UpdateTable,DescribeTable,DescribeTable"));
    }

    [Test]
    public async Task SendAsync_StreamUpdateRejectedAndAnotherViewIsOn_ReportsDrift()
    {
        // Arrange (both found it off, and the other one won with another view)
        using var handler = new StubHandler();
        handler.Enqueue(StubResponse.Json(Found("ACTIVE", PartitionKey)));
        handler.Enqueue(StubResponse.DynamoDbError("ValidationException", "Table already has an enabled stream: TableName: Shop"));
        handler.Enqueue(StubResponse.Json(Found("ACTIVE", $"{PartitionKey},{NewImageStream}")));
        using var client = TestClient.Create(handler, new ManualTimeProvider());

        // Act
        var result = await client.Table("Shop", "pk").CreateTable().Stream(StreamViewType.KeysOnly).IfNotExists().SendAsync();

        // Assert
        await Assert.That((result.StreamEnabled, result.Drift.Single(), Operations(handler)))
            .IsEqualTo((false, new TableDrift(TableDriftKind.StreamDiffers, null, OtherView), "DescribeTable,UpdateTable,DescribeTable"));
    }

    [Test]
    [Arguments("ValidationException")]
    [Arguments("ResourceInUseException")]
    public async Task SendAsync_StreamUpdateRejectedAndStillOff_SurfacesTheError(string code)
    {
        // Arrange (no race that was lost)
        using var handler = new StubHandler();
        handler.Enqueue(StubResponse.Json(Found("ACTIVE", PartitionKey)));
        handler.Enqueue(StubResponse.DynamoDbError(code, "Refused."));
        handler.Enqueue(StubResponse.Json(Found("ACTIVE", PartitionKey)));
        using var client = TestClient.Create(handler, new ManualTimeProvider());
        var command = client.Table("Shop", "pk").CreateTable().Stream(StreamViewType.KeysOnly).IfNotExists();

        // Act
        var failure = await TestClient.CaptureAsync<DynamoDbException>(async () => await command.SendAsync());

        // Assert
        await Assert.That((failure.ErrorCode, failure.OperationName, Operations(handler))).IsEqualTo((code, (string?)"UpdateTable", "DescribeTable,UpdateTable,DescribeTable"));
    }

    [Test]
    public async Task SendAsync_StreamUpdateFailsOtherwise_SurfacesWithoutALook()
    {
        // Arrange
        using var handler = new StubHandler();
        handler.Enqueue(StubResponse.Json(Found("ACTIVE", PartitionKey)));
        handler.Enqueue(StubResponse.DynamoDbError("AccessDeniedException", "No."));
        using var client = TestClient.Create(handler, new ManualTimeProvider());
        var command = client.Table("Shop", "pk").CreateTable().Stream(StreamViewType.KeysOnly).IfNotExists();

        // Act
        await TestClient.CaptureAsync<AccessDeniedException>(async () => await command.SendAsync());

        // Assert
        await Assert.That(Operations(handler)).IsEqualTo("DescribeTable,UpdateTable");
    }

    [Test]
    public async Task SendAsync_StreamOnAFoundTableThatNeverListsADeclaredIndex_FailsAtTheFifthLookAndLeavesItOff()
    {
        // Arrange (the implied wait ends early the way a wait that was asked for does)
        var time = new ManualTimeProvider();
        var started = time.GetUtcNow();
        using var handler = new StubHandler(_ => StubResponse.Json(Described($$"""{{OrderKey}},{{OrderAttributes}},"GlobalSecondaryIndexes":[{{ByTracking}}],"LocalSecondaryIndexes":[{{Lsi1}}]""")));
        using var client = TestClient.Create(handler, time);

        // Act
        var sending = client.Table<SchemaOrder>("Shop").CreateTable().Stream(StreamViewType.KeysOnly).IfNotExists().SendAsync().AsTask();
        await AdvanceThroughDelaysAsync(sending, time, Forever);
        var failure = await TestClient.CaptureAsync<TableDriftException>(() => sending);

        // Assert
        await Assert.That((failure.Drift.Single().IndexName, time.GetUtcNow() - started, Operations(handler).Contains("UpdateTable", StringComparison.Ordinal)))
            .IsEqualTo(((string?)"GSI1", TimeSpan.FromMilliseconds(1500), false));
    }

    [Test]
    public async Task SendAsync_StreamOnATableThatStaysUpdatingAfterTheUpdate_GivesUpAfterTheDefaultWait()
    {
        // Arrange
        var time = new ManualTimeProvider();
        var started = time.GetUtcNow();
        using var handler = new StubHandler();
        handler.Enqueue(StubResponse.Json(Found("ACTIVE", PartitionKey)));
        handler.Enqueue(StubResponse.Json(StreamUpdated("UPDATING")));
        handler.DefaultResponse = StubResponse.Json(Found("UPDATING", $"{PartitionKey},{KeysOnlyStream}"));
        using var client = TestClient.Create(handler, time);

        // Act
        var sending = client.Table("Shop", "pk").CreateTable().Stream(StreamViewType.KeysOnly).IfNotExists().SendAsync().AsTask();
        await AdvanceThroughDelaysAsync(sending, time, Forever);
        var failure = await TestClient.CaptureAsync<TableNotActiveException>(() => sending);

        // Assert
        await Assert.That((failure.LastStatus, time.GetUtcNow() - started)).IsEqualTo(((TableStatus?)TableStatus.Updating, TimeSpan.FromMinutes(5)));
    }

    [Test]
    public async Task SendAsync_StreamWithAWaitOfItsOwn_WaitsThatLongAfterTheUpdate()
    {
        // Arrange
        var time = new ManualTimeProvider();
        var started = time.GetUtcNow();
        using var handler = new StubHandler();
        handler.Enqueue(StubResponse.Json(Found("ACTIVE", PartitionKey)));
        handler.Enqueue(StubResponse.Json(StreamUpdated("UPDATING")));
        handler.DefaultResponse = StubResponse.Json(Found("UPDATING", $"{PartitionKey},{KeysOnlyStream}"));
        using var client = TestClient.Create(handler, time);

        // Act
        var sending = client.Table("Shop", "pk").CreateTable().Stream(StreamViewType.KeysOnly).IfNotExists().WaitUntilActive(TimeSpan.FromSeconds(1)).SendAsync().AsTask();
        await AdvanceThroughDelaysAsync(sending, time, Forever);
        await TestClient.CaptureAsync<TableNotActiveException>(() => sending);

        // Assert
        await Assert.That(time.GetUtcNow() - started).IsEqualTo(TimeSpan.FromSeconds(1));
    }

    [Test]
    public async Task SendAsync_StreamAndTimeToLiveOnAFoundTable_TurnsTheStreamOnThenWaitsThenTimeToLive()
    {
        // Arrange
        using var handler = new StubHandler();
        handler.Enqueue(StubResponse.Json(Found("ACTIVE", PartitionKey)));
        handler.Enqueue(StubResponse.Json(StreamUpdated("UPDATING")));
        handler.Enqueue(StubResponse.Json(Found("ACTIVE", $"{PartitionKey},{KeysOnlyStream}")));
        handler.Enqueue(StubResponse.Json(Disabled));
        handler.Enqueue(StubResponse.Json(Updated));
        using var client = TestClient.Create(handler, new ManualTimeProvider());

        // Act
        var result = await client.Table("Shop", "pk").CreateTable().Stream(StreamViewType.KeysOnly).TimeToLive("expires").IfNotExists().SendAsync();

        // Assert
        await Assert.That((Operations(handler), result.StreamEnabled, result.TimeToLiveEnabled))
            .IsEqualTo(("DescribeTable,UpdateTable,DescribeTable,DescribeTimeToLive,UpdateTimeToLive", true, true));
    }

    [Test]
    public async Task SendAsync_NewTableWithAStream_SaysItTurnedNoStreamOn()
    {
        // Arrange (the create carried the stream)
        using var handler = new StubHandler();
        handler.Enqueue(NotFound());
        handler.Enqueue(StubResponse.Json(Created));
        using var client = TestClient.Create(handler);

        // Act
        var result = await client.Table("Shop", "pk").CreateTable().Stream(StreamViewType.KeysOnly).IfNotExists().SendAsync();

        // Assert
        await Assert.That((result.Created, result.StreamEnabled, Operations(handler))).IsEqualTo((true, false, "DescribeTable,CreateTable"));
    }

    [Test]
    public async Task SendAsync_Stream_HasOneSpanPerRequest()
    {
        // Arrange
        using var capture = new ActivityCapture();
        using var handler = new StubHandler();
        handler.Enqueue(StubResponse.Json(Found("ACTIVE", PartitionKey)));
        handler.Enqueue(StubResponse.Json(StreamUpdated("UPDATING")));
        handler.Enqueue(StubResponse.Json(Found("ACTIVE", $"{PartitionKey},{KeysOnlyStream}")));
        using var client = TestClient.Create(handler, new ManualTimeProvider());

        // Act
        await client.Table("Shop", "pk").CreateTable().Stream(StreamViewType.KeysOnly).IfNotExists().SendAsync();

        // Assert
        await Assert.That(string.Join(",", capture.All.Select(static span => span.OperationName))).IsEqualTo("DynamoDB.DescribeTable,DynamoDB.UpdateTable,DynamoDB.DescribeTable");
    }

    [Test]
    public async Task SendAsync_TimeoutWhileTurningTheStreamOn_SaysSo()
    {
        // Arrange
        var time = new ManualTimeProvider();
        var found = Found("ACTIVE", PartitionKey);
        using var handler = new DelegateHandler(async (request, ct) =>
        {
            if (request.Headers.GetValues("X-Amz-Target").Single().EndsWith("DescribeTable", StringComparison.Ordinal))
            {
                return new HttpResponseMessage { Content = new StringContent(found) };
            }

            await Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, ct);
            return new HttpResponseMessage();
        });
        using var client = TestClient.Create(handler, time, attemptTimeout: TimeSpan.FromHours(1));
        var sending = client.Table("Shop", "pk").CreateTable().Stream(StreamViewType.KeysOnly).IfNotExists().Timeout(TimeSpan.FromSeconds(10)).SendAsync().AsTask();

        // Act
        await AdvanceThroughDelaysAsync(sending, time, TimeSpan.FromHours(1));
        var failure = await TestClient.CaptureAsync<TimeoutException>(() => sending);

        // Assert
        await Assert.That(failure.Message).Contains("it was turning the stream on.", StringComparison.Ordinal);
    }

    [Test]
    public async Task SendAsync_TimeoutWhileWaitingAfterTheStreamWasTurnedOn_SaysSo()
    {
        // Arrange
        var time = new ManualTimeProvider();
        using var handler = new StubHandler();
        handler.Enqueue(StubResponse.Json(Found("ACTIVE", PartitionKey)));
        handler.Enqueue(StubResponse.Json(StreamUpdated("UPDATING")));
        handler.DefaultResponse = StubResponse.Json(Found("UPDATING", $"{PartitionKey},{KeysOnlyStream}"));
        using var client = TestClient.Create(handler, time);
        var sending = client.Table("Shop", "pk").CreateTable().Stream(StreamViewType.KeysOnly).IfNotExists().Timeout(TimeSpan.FromSeconds(10)).SendAsync().AsTask();

        // Act
        await AdvanceThroughDelaysAsync(sending, time, Forever);
        var failure = await TestClient.CaptureAsync<TimeoutException>(() => sending);

        // Assert
        await Assert.That((failure.GetType(), failure.Message.Contains("it was waiting for the table to become active.", StringComparison.Ordinal))).IsEqualTo((typeof(TimeoutException), true));
    }

    [Test]
    public async Task SendAsync_FailOnDriftOverAStreamOfAnotherView_ThrowsBeforeAnyWait()
    {
        // Arrange (time to live would wait for the table first)
        using var handler = new StubHandler(_ => StubResponse.Json(Found("CREATING", $"{PartitionKey},{NewImageStream}")));
        using var client = TestClient.Create(handler, new ManualTimeProvider());
        var command = client.Table("Shop", "pk").CreateTable().Stream(StreamViewType.KeysOnly).TimeToLive("expires").FailOnDrift();

        // Act
        var failure = await TestClient.CaptureAsync<TableDriftException>(async () => await command.SendAsync());

        // Assert
        await Assert.That((failure.Drift.Single().Kind, Operations(handler))).IsEqualTo((TableDriftKind.StreamDiffers, "DescribeTable"));
    }

    [Test]
    public async Task SendAsync_FailOnDriftOverATableWithoutAStreamThatLacksAnIndex_ThrowsBeforeTheUpdateTable()
    {
        // Arrange
        using var handler = new StubHandler(_ => StubResponse.Json(Described($$"""{{OrderKey}},{{OrderAttributes}},"GlobalSecondaryIndexes":[{{Gsi1}},{{ByTracking}}]""")));
        using var client = TestClient.Create(handler, new ManualTimeProvider());
        var command = client.Table<SchemaOrder>("Shop").CreateTable().Stream(StreamViewType.KeysOnly).FailOnDrift();

        // Act
        var failure = await TestClient.CaptureAsync<TableDriftException>(async () => await command.SendAsync());

        // Assert
        await Assert.That((failure.Drift.Single().IndexName, Operations(handler))).IsEqualTo(((string?)"LSI1", "DescribeTable"));
    }

    [Test]
    public async Task SendAsync_FailOnDriftOverATableWithoutAStreamAndTimeToLiveElsewhere_TurnsTheStreamOnThenThrows()
    {
        // Arrange (time to live is looked at once the table is active again, and the stream stays on)
        using var handler = new StubHandler();
        handler.Enqueue(StubResponse.Json(Found("ACTIVE", PartitionKey)));
        handler.Enqueue(StubResponse.Json(StreamUpdated("ACTIVE")));
        handler.Enqueue(StubResponse.Json(TimeToLive("ENABLED", "other")));
        using var client = TestClient.Create(handler, new ManualTimeProvider());
        var command = client.Table("Shop", "pk").CreateTable().Stream(StreamViewType.KeysOnly).TimeToLive("expires").FailOnDrift();

        // Act
        var failure = await TestClient.CaptureAsync<TableDriftException>(async () => await command.SendAsync());

        // Assert
        await Assert.That((failure.Drift.Single().Kind, Operations(handler))).IsEqualTo((TableDriftKind.TimeToLiveDiffers, "DescribeTable,UpdateTable,DescribeTimeToLive"));
    }

    [Test]
    public async Task SendAsync_FailOnDriftAndStreamUpdateRejectedForAnotherView_ThrowsBeforeTimeToLive()
    {
        // Arrange (the other instance won with another view)
        using var handler = new StubHandler();
        handler.Enqueue(StubResponse.Json(Found("ACTIVE", PartitionKey)));
        handler.Enqueue(StubResponse.DynamoDbError("ValidationException", "Table already has an enabled stream: TableName: Shop"));
        handler.Enqueue(StubResponse.Json(Found("ACTIVE", $"{PartitionKey},{NewImageStream}")));
        using var client = TestClient.Create(handler, new ManualTimeProvider());
        var command = client.Table("Shop", "pk").CreateTable().Stream(StreamViewType.KeysOnly).TimeToLive("expires").FailOnDrift();

        // Act
        var failure = await TestClient.CaptureAsync<TableDriftException>(async () => await command.SendAsync());

        // Assert
        await Assert.That((failure.Drift.Single(), Operations(handler))).IsEqualTo((new TableDrift(TableDriftKind.StreamDiffers, null, OtherView), "DescribeTable,UpdateTable,DescribeTable"));
    }

    [Test]
    public async Task SendAsync_StreamThatAnotherInstanceTurnedOnDuringTheWait_SendsNoUpdateTable()
    {
        // Arrange (the first look finds the table creating without a stream, and the look that ends the wait finds it on)
        var time = new ManualTimeProvider();
        using var handler = new StubHandler();
        handler.Enqueue(StubResponse.Json(Found("CREATING", PartitionKey)));
        handler.Enqueue(StubResponse.Json(Found("ACTIVE", $"{PartitionKey},{KeysOnlyStream}")));
        using var client = TestClient.Create(handler, time);

        // Act
        var result = await client.Table("Shop", "pk").CreateTable().Stream(StreamViewType.KeysOnly).IfNotExists().SendAsync();

        // Assert
        await Assert.That((Operations(handler), result.StreamEnabled, result.Drift.Count)).IsEqualTo(("DescribeTable,DescribeTable", false, 0));
    }

    [Test]
    public async Task SendAsync_FailOnDriftAndAnotherViewTurnedOnDuringTheWait_ThrowsBeforeTimeToLive()
    {
        // Arrange
        using var handler = new StubHandler();
        handler.Enqueue(StubResponse.Json(Found("CREATING", PartitionKey)));
        handler.Enqueue(StubResponse.Json(Found("ACTIVE", $"{PartitionKey},{NewImageStream}")));
        using var client = TestClient.Create(handler, new ManualTimeProvider());
        var command = client.Table("Shop", "pk").CreateTable().Stream(StreamViewType.KeysOnly).TimeToLive("expires").FailOnDrift();

        // Act
        var failure = await TestClient.CaptureAsync<TableDriftException>(async () => await command.SendAsync());

        // Assert
        await Assert.That((failure.Drift.Single(), Operations(handler))).IsEqualTo((new TableDrift(TableDriftKind.StreamDiffers, null, OtherView), "DescribeTable,DescribeTable"));
    }

    [Test]
    public async Task SendAsync_UpdateOfTheStreamAnswersLater_DoesNotResumeOnTheContextOfTheCaller()
    {
        // Arrange
        var held = new HeldResponses(1, StubResponse.Json(Found("ACTIVE", PartitionKey)), StubResponse.Json(StreamUpdated("ACTIVE")));

        // Act
        var posts = await PostsAsync(held, static table => table.CreateTable().Stream(StreamViewType.KeysOnly).IfNotExists());

        // Assert
        await Assert.That(posts).IsEqualTo(0);
    }

    [Test]
    public async Task SendAsync_LookAfterARejectedUpdateOfTheStreamAnswersLater_DoesNotResumeOnTheContextOfTheCaller()
    {
        // Arrange (another instance turned it on first)
        var held = new HeldResponses(
            2,
            StubResponse.Json(Found("ACTIVE", PartitionKey)),
            StubResponse.DynamoDbError("ValidationException", "Table already has an enabled stream: TableName: Shop"),
            StubResponse.Json(Found("ACTIVE", $"{PartitionKey},{KeysOnlyStream}")));

        // Act
        var posts = await PostsAsync(held, static table => table.CreateTable().Stream(StreamViewType.KeysOnly).IfNotExists());

        // Assert
        await Assert.That(posts).IsEqualTo(0);
    }

    [Test]
    public async Task SendAsync_WaitAfterTheUpdateOfTheStreamAnswersLater_DoesNotResumeOnTheContextOfTheCaller()
    {
        // Arrange
        var held = new HeldResponses(2, StubResponse.Json(Found("ACTIVE", PartitionKey)), StubResponse.Json(StreamUpdated("UPDATING")), StubResponse.Json(Found("ACTIVE", $"{PartitionKey},{KeysOnlyStream}")));

        // Act
        var posts = await PostsAsync(held, static table => table.CreateTable().Stream(StreamViewType.KeysOnly).IfNotExists());

        // Assert
        await Assert.That(posts).IsEqualTo(0);
    }

    private static string Found(string status, string members) => "{\"Table\":{\"TableName\":\"Shop\",\"TableStatus\":\"" + status + "\"," + members + "}}";

    private static string StreamUpdated(string status) =>
        "{\"TableDescription\":{\"TableName\":\"Shop\",\"TableStatus\":\"" + status + "\"," + PartitionKey + ",\"StreamSpecification\":{\"StreamEnabled\":true,\"StreamViewType\":\"KEYS_ONLY\"}}}";
}
