namespace Hakobu.Core.Tests;

using Hakobu.Core;

public class MoveQueueTests {
    [Fact]
    public async Task Steps_added_while_busy_run_in_order_and_none_are_dropped() {
        var queue = new MoveQueue();
        var log = new List<int>();
        var gate = new TaskCompletionSource();
        var done = new TaskCompletionSource();
        queue.Drained += () => done.TrySetResult();

        queue.Enqueue(async () => { await gate.Task; log.Add(1); });
        Assert.True(queue.IsBusy);
        queue.Enqueue(() => log.Add(2));
        queue.Enqueue(async () => { await Task.Yield(); log.Add(3); });
        Assert.Equal(2, queue.Count);

        gate.SetResult();
        await done.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal([1, 2, 3], log);
        Assert.True(queue.IsIdle);
    }

    [Fact]
    public async Task A_failing_step_does_not_stop_the_queue() {
        var queue = new MoveQueue();
        var errors = new List<Exception>();
        var log = new List<int>();
        var done = new TaskCompletionSource();
        queue.StepFailed += errors.Add;
        queue.Drained += () => done.TrySetResult();

        var gate = new TaskCompletionSource();
        queue.Enqueue(async () => { await gate.Task; throw new InvalidOperationException(); });
        queue.Enqueue(() => log.Add(1));
        gate.SetResult();
        await done.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Single(errors);
        Assert.Equal([1], log);
    }
}
