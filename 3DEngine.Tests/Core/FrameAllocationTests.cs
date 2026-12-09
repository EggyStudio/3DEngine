using FluentAssertions;

namespace Engine.Tests.Core;

/// <summary>What a frame allocates on the managed heap once an app has settled.</summary>
// In the collection of the logger's tests, which turn per-frame logging on for a while.
[Collection("E3D")]
[Trait("Category", "Unit")]
public class FrameAllocationTests
{
    private sealed class First;
    private sealed class Second;
    private sealed class Third;

    [Fact]
    public void A_Frame_Of_Systems_In_Parallel_And_In_Order_With_The_Profile_Allocates_Nothing_Once_It_Has_Run()
    {
        var logged = LogConfig.PerFrameLogging;
        LogConfig.PerFrameLogging = false;
        try
        {
            var app = new App();
            app.AddPlugin(new FrameProfilePlugin());
            var runs = new int[8];
            // A parallel stage of a reader, two writers of one resource, a system that names no
            // access and one held to the main thread, a parallel stage with one skipped, and the
            // render stage, which runs its systems in order.
            app.AddSystem(Stage.Update, new SystemDescriptor(_ => runs[0]++, "Reads.First").Read<First>());
            app.AddSystem(Stage.Update, new SystemDescriptor(_ => runs[1]++, "Writes.Second").Write<Second>());
            app.AddSystem(Stage.Update, new SystemDescriptor(_ => runs[2]++, "Writes.Second.Too").Write<Second>());
            app.AddSystem(Stage.Update, new SystemDescriptor(_ => runs[3]++, "Names.Nothing"));
            app.AddSystem(Stage.Update, new SystemDescriptor(_ => runs[4]++, "Main.Thread").MainThreadOnly());
            app.AddSystem(Stage.PreUpdate, new SystemDescriptor(_ => runs[5]++, "Skipped").Read<First>().RunIf(_ => false));
            app.AddSystem(Stage.PreUpdate, new SystemDescriptor(_ => runs[5]++, "Runs").Read<First>());
            app.AddSystem(Stage.Render, new SystemDescriptor(_ => runs[6]++, "Render.One"));
            app.AddSystem(Stage.Render, new SystemDescriptor(_ => runs[7]++, "Render.Two"));
            for (int i = 0; i < 3; i++)
            {
                app.BeginFrame();
                app.EndFrame();
            }

            var before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++)
            {
                app.BeginFrame();
                app.EndFrame();
            }
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            allocated.Should().Be(0, "a stage's batches are built once, the profile's names made once and a trace not wanted is not written");
            runs.Should().Equal(103, 103, 103, 103, 103, 103, 103, 103);
            var profile = app.World.Resource<FrameProfile>();
            profile.Frames.Should().Be(103);
            profile.Report().Should().Contain("system.Update.Writes.Second", "the profile still reads each system");
            app.Schedule.Diagnostics.StageBatches[Stage.Update].Should().HaveCount(4, "the reader and the first writer share a batch");
        }
        finally
        {
            LogConfig.PerFrameLogging = logged;
        }
    }

    [Fact]
    public void A_Batch_Run_On_Several_Threads_Allocates_Nothing_On_The_Calling_Thread_Once_It_Has_Run()
    {
        var logged = LogConfig.PerFrameLogging;
        LogConfig.PerFrameLogging = false;
        try
        {
            var app = new App();
            var together = 0;
            var apps = new App?[3];
            // A batch of three systems, one of which is set as having taken longer than a batch on
            // the calling thread may before each frame's update, so each frame hands the batch to
            // the thread pool, as a stall on a slow machine does once. The time is set rather than
            // measured, so the test does not hang on how busy the machine is.
            var slow = new SystemDescriptor(_ =>
            {
                if (Schedule.RunningInParallel) together++;
                apps[0] = App.Current;
            }, "Slow").Read<First>();
            slow.LastMilliseconds = 5;
            app.AddSystem(Stage.Update, slow);
            app.AddSystem(Stage.Update, new SystemDescriptor(_ => apps[1] = App.Current, "Writes.Second").Write<Second>());
            app.AddSystem(Stage.Update, new SystemDescriptor(_ => apps[2] = App.Current, "Writes.Third").Write<Third>());
            app.AddSystem(Stage.PostUpdate, new SystemDescriptor(_ => slow.LastMilliseconds = 5, "Sets.Slow"));
            for (int i = 0; i < 3; i++)
            {
                app.BeginFrame();
                app.EndFrame();
            }

            var before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++)
            {
                app.BeginFrame();
                app.EndFrame();
            }
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            allocated.Should().Be(0, "the schedule keeps the run it hands a batch to and makes no delegate or task for it");
            together.Should().Be(103, "every frame runs the batch on several threads");
            apps.Should().AllSatisfy(made => made.Should().BeSameAs(app), "the threads that help run in the calling thread's context");
            app.Schedule.Diagnostics.StageBatches[Stage.Update].Should().HaveCount(1);
        }
        finally
        {
            LogConfig.PerFrameLogging = logged;
        }
    }

    [Fact]
    public void A_Batch_First_Run_On_Several_Threads_By_A_Stall_Allocates_Nothing_On_The_Calling_Thread()
    {
        var logged = LogConfig.PerFrameLogging;
        LogConfig.PerFrameLogging = false;
        try
        {
            var app = new App();
            var together = 0;
            var batch = new[]
            {
                new SystemDescriptor(_ =>
                {
                    if (Schedule.RunningInParallel) together++;
                }, "Slow").Read<First>(),
                new SystemDescriptor(_ => { }, "Writes.Second").Write<Second>(),
                new SystemDescriptor(_ => { }, "Writes.Third").Write<Third>(),
            };
            foreach (var desc in batch) app.AddSystem(Stage.Update, desc);
            // The batch runs on the calling thread while the app settles, its times set to none
            // before each frame, since a first run that compiles a system can take longer than a
            // batch on the calling thread may.
            for (int i = 0; i < 3; i++)
            {
                foreach (var desc in batch) desc.LastMilliseconds = 0;
                app.BeginFrame();
                app.EndFrame();
            }
            // The pool is given a thread that waits for work, since queueing to a pool with none
            // makes a thread on the thread that queues.
            using (var started = new ManualResetEventSlim())
            {
                ThreadPool.QueueUserWorkItem(_ => started.Set());
                started.Wait();
            }

            // A stall, as a busy machine makes in any frame, sets one system as having taken
            // longer than a batch on the calling thread may, so the frame measured is the first to
            // hand the batch to the thread pool. The count of runs on several threads starts at
            // that frame, since a batch any schedule runs on the pool raises the flag it reads.
            batch[0].LastMilliseconds = 5;
            together = 0;
            var before = GC.GetAllocatedBytesForCurrentThread();
            app.BeginFrame();
            app.EndFrame();
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            allocated.Should().Be(0, "the schedule makes the run it hands a batch to when it is made");
            together.Should().Be(1, "the frame measured runs the batch on several threads");
        }
        finally
        {
            LogConfig.PerFrameLogging = logged;
        }
    }
}
