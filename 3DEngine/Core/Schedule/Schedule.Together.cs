namespace Engine;

public sealed partial class Schedule
{
    // The run the schedule hands its heavy batches to, made with the schedule and kept from one
    // batch to the next, so a batch handed to it makes no run on the calling thread, the first
    // included. A batch can first be heavy on a frame that stalls, long after the app has settled.
    // A second batch of the schedule run while one runs takes a new one.
    private BatchRun? _idleRun;

    // Runs a batch on the calling thread and on the thread pool's threads together, each thread
    // taking the next system no thread has taken, and returns once every system has run and every
    // thread the batch was handed to has let go of it.
    private void RunTogether(Stage stage, List<SystemDescriptor> batch, World world)
    {
        var run = Interlocked.Exchange(ref _idleRun, null) ?? new BatchRun(this);
        Interlocked.Increment(ref _parallelBatches);
        try
        {
            run.Run(stage, batch, world);
        }
        finally
        {
            Interlocked.Decrement(ref _parallelBatches);
            Volatile.Write(ref _idleRun, run);
        }
    }

    // One batch's run, queued to the thread pool as its own work item once for each thread that
    // helps. Each thread that starts it queues the next while two systems are left untaken, so the
    // pool is asked for no more threads than the batch keeps busy. The thread that ran the batch
    // waits for every one it queued, which then holds none of it, so the next batch can take the
    // same run.
    private sealed class BatchRun(Schedule schedule) : IThreadPoolWorkItem
    {
        private static readonly ContextCallback RunTakenIn = state => ((BatchRun)state!).RunTaken();

        // Waited on with Monitor, whose wait makes nothing on the managed heap, where a
        // ManualResetEventSlim makes its lock the first time a wait blocks.
        private readonly object _released = new();
        private Stage _stage;
        private List<SystemDescriptor> _batch = [];
        private World? _world;
        // The calling thread's context, which carries the app the flow made (App.Current) to the
        // threads that help.
        private ExecutionContext? _context;
        private int _taken;
        private int _holders;
        private int _helpers;
        private int _mostHelpers;
        private Exception? _thrown;

        public void Run(Stage stage, List<SystemDescriptor> batch, World world)
        {
            _stage = stage;
            _batch = batch;
            _world = world;
            _context = ExecutionContext.Capture();
            _taken = 0;
            _helpers = 0;
            _mostHelpers = Math.Min(batch.Count, Environment.ProcessorCount) - 1;
            _holders = 1;
            try
            {
                Help();
                RunTaken();
            }
            finally
            {
                if (Interlocked.Decrement(ref _holders) != 0)
                    lock (_released)
                        while (Volatile.Read(ref _holders) != 0)
                            Monitor.Wait(_released);
                _world = null;
                _context = null;
            }
            if (_thrown is { } thrown)
            {
                _thrown = null;
                throw new AggregateException(thrown);
            }
        }

        public void Execute()
        {
            try
            {
                Help();
                if (_context is { } context)
                    ExecutionContext.Run(context, RunTakenIn, this);
                else
                    RunTaken();
            }
            finally
            {
                if (Interlocked.Decrement(ref _holders) == 0)
                    lock (_released)
                        Monitor.PulseAll(_released);
            }
        }

        // Queues one more thread while two systems are left untaken and the batch has a thread
        // for each of them, counting it as holding the run before it is queued.
        private void Help()
        {
            if (_batch.Count - Volatile.Read(ref _taken) < 2) return;
            if (Interlocked.Increment(ref _helpers) > _mostHelpers) return;
            Interlocked.Increment(ref _holders);
            ThreadPool.UnsafeQueueUserWorkItem(this, preferLocal: false);
        }

        // Runs the systems no thread has taken, one at a time. A run condition that throws stops
        // every thread taking more and is thrown on the calling thread once the batch is done.
        private void RunTaken()
        {
            try
            {
                int index;
                while ((index = Interlocked.Increment(ref _taken) - 1) < _batch.Count)
                    schedule.ExecuteSystem(_stage, _batch[index], _world!);
            }
            catch (Exception ex)
            {
                Interlocked.CompareExchange(ref _thrown, ex, null);
                Volatile.Write(ref _taken, _batch.Count);
            }
        }
    }
}
