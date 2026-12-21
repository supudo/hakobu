namespace Hakobu.Core;

// Input queue: every step asked for while an animation runs is kept and played in order, never dropped.
// Each step is an async action (apply the move, then await its animation). Not thread-safe: use it from one
// thread (the UI thread).
public sealed class MoveQueue {
    private readonly Queue<Func<Task>> _queue = new();

    // Steps waiting to run, not counting the one running now.
    public int Count => _queue.Count;
    // True while a step runs.
    public bool IsBusy { get; private set; }
    // True when nothing runs and nothing waits.
    public bool IsIdle => !IsBusy && _queue.Count == 0;

    // Raised when a step throws. The queue keeps running.
    public event Action<Exception>? StepFailed;
    // Raised when the queue becomes empty after running steps.
    public event Action? Drained;

    public void Clear() => _queue.Clear();

    public void Enqueue(Func<Task> step) {
        _queue.Enqueue(step);
        if (!IsBusy) {
            _ = RunAsync();
        }
    }

    public void Enqueue(Action step) => Enqueue(() => { step(); return Task.CompletedTask; });

    private async Task RunAsync() {
        IsBusy = true;
        try {
            while (_queue.Count > 0) {
                var step = _queue.Dequeue();
                try { await step(); } catch (Exception e) { StepFailed?.Invoke(e); }
            }
        } finally {
            IsBusy = false;
        }
        Drained?.Invoke();
    }
}
