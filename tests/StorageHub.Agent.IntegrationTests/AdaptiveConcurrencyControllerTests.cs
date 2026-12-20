namespace StorageHub.Agent.IntegrationTests;

public sealed class AdaptiveConcurrencyControllerTests
{
    /// <summary>
    /// The controller judges what the workers achieve together over a window, so a run of small
    /// files ramps it rather than holding it at the floor, a real fall backs it off, and new bounds
    /// taken while it runs keep its place where they can.
    /// </summary>
    [Fact]
    public void Ramps_on_aggregate_throughput_backs_off_on_regression_and_takes_new_bounds_live()
    {
        var time = new SteppedTimeProvider();
        var controller = new AdaptiveConcurrencyController(enabled: true, minimum: 1, maximum: 16, time);
        Assert.Equal(1, controller.CurrentLimit);

        // Two healthy windows of large files take a step.
        Window(controller, time, files: 1, bytesEach: 10_000_000);
        Window(controller, time, files: 1, bytesEach: 10_000_000);
        Assert.Equal(2, controller.CurrentLimit);

        // Small files: bytes per second collapse but files per second climb. Judged per file this
        // read as a regression and pinned the queue at one transfer; together it is healthy.
        Window(controller, time, files: 20, bytesEach: 1_024);
        Window(controller, time, files: 20, bytesEach: 1_024);
        Assert.Equal(3, controller.CurrentLimit);

        // Both measures falling is a regression, and costs a step.
        Window(controller, time, files: 1, bytesEach: 1);
        Assert.Equal(2, controller.CurrentLimit);

        // Failures back off too, never past the floor.
        for (var i = 0; i < 5; i++) controller.ReportFailure();
        Assert.Equal(1, controller.CurrentLimit);

        // New bounds while adaptive keep its place, moved inside them.
        controller.Reconfigure(enabled: true, minimum: 4, maximum: 32);
        Assert.Equal(4, controller.CurrentLimit);

        // Manual runs at the ceiling and ignores failures; back to adaptive starts at the floor.
        controller.Reconfigure(enabled: false, minimum: 1, maximum: 24);
        controller.ReportFailure();
        Assert.Equal(24, controller.CurrentLimit);
        controller.Reconfigure(enabled: true, minimum: 2, maximum: 24);
        Assert.Equal(2, controller.CurrentLimit);

        Assert.Throws<ArgumentOutOfRangeException>(() => controller.Reconfigure(true, 1, 65));
    }

    /// <summary>Completes <paramref name="files"/> transfers across one measuring window.</summary>
    private static void Window(AdaptiveConcurrencyController controller, SteppedTimeProvider time, int files, long bytesEach)
    {
        for (var i = 1; i < files; i++) controller.ReportSuccess(bytesEach);
        time.Advance(AdaptiveConcurrencyController.Window);
        controller.ReportSuccess(bytesEach);
    }

    /// <summary>A clock whose timestamps move only when told, which is what the window reads.</summary>
    private sealed class SteppedTimeProvider : TimeProvider
    {
        private long _ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Interlocked.Read(ref _ticks);

        public void Advance(TimeSpan elapsed) => Interlocked.Add(ref _ticks, elapsed.Ticks);
    }
}
