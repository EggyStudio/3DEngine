using System.Globalization;
using System.Numerics;
using FluentAssertions;
using RadianceCascades;
using Xunit.Abstractions;
using static Engine.E3D;

namespace Engine.Tests.Rendering;

/// <summary>
/// The RadianceCascades module's split cascades kept on the device through the engine's store
/// (<c>gi_split_store.slang</c>), its uints changed by the device's atomics from many threads at
/// once, over the module's own corridor, room and rays among boxes, read against what the module's
/// tests read of the same store run a thread after another on the CPU.
/// </summary>
[Collection("E3D")]
[Trait("Category", "Render")]
public sealed class SplitStoreTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly int _validationErrorsBefore = GraphicsDevice.ValidationErrors.Count;

    public SplitStoreTests(ITestOutputHelper output)
    {
        _output = output;
        var config = Config.Default.WithWindow("split store", 32, 32) with { Headless = true, Offscreen = true };
        UseApp(new App(config).AddPlugin(new DefaultPlugins()));
    }

    public void Dispose()
    {
        GraphicsDevice.ValidationErrors.Skip(_validationErrorsBefore).Should().BeEmpty("the validation layer, where it runs, reports nothing wrong with the store's dispatches");
        CloseWindow();
        UseApp(null);
    }

    [Fact]
    public void Lavapipe_Before_Mesa_26_3_Faults_In_The_Split_Kernel_And_Its_Later_Mesa_And_A_GPU_Do_Not()
    {
        // lavapipe numbers its driver as Mesa is numbered, Mesa 25.2.8's ending the process in the
        // trace and 26.3.1's running it, and a GPU's driver runs it whatever its number.
        static GraphicsAdapterInfo Lavapipe(string mesa) => new("llvmpipe (LLVM 20.1.2, 256 bits)", 0x10005, 0, GraphicsDeviceType.Cpu, mesa, "1.4.318");
        Lavapipe("25.2.8").FaultsSplitTrace.Should().BeTrue("Mesa 25.2.8's lavapipe ends the process in the trace");
        Lavapipe("26.3.1").FaultsSplitTrace.Should().BeFalse("Mesa 26.3.1's lavapipe runs the trace");
        new GraphicsAdapterInfo("NVIDIA Test GPU", 0x10DE, 0x5678, GraphicsDeviceType.DiscreteGpu, "25.2.8.0", "1.4.312").FaultsSplitTrace
            .Should().BeFalse("a GPU runs the trace whatever its driver's number");
    }

    // The module's tests' store, its finest cascade's probes half a unit apart.
    private static readonly SplitStoreShape Shape = new() { Slots = 4096, Spacing = 0.5f, Cascades = 4 };

    // The module's passes over the engine's store, one a dispatch picked by pass, the seen points
    // and the boxes the rays meet as the module's CPU kernel gives them, each point its place with
    // 1 in w where the eye sees it then its normal, each box its low corner with its light in w
    // then its high corner, in a world's cube 128 a side about its middle. Each seen point sends
    // one ray a frame, as the module's CPU kernel sends it unless its fresh probes' frames are
    // given.
    private const string Kernel = """
        import gi_split_store;

        uniform uint pass;
        uniform float3 eye;
        uniform uint frame;
        uniform uint cascade;
        uniform uint count;
        uniform uint boxCount;
        uniform float sky;
        uniform uint slots;
        uniform float spacing;
        uniform uint cascades;

        StructuredBuffer<float4> points;
        RWStructuredBuffer<Atomic<uint>> uints;
        RWStructuredBuffer<Atomic<uint>> sumsLight;
        RWStructuredBuffer<Atomic<uint>> sumsRays;
        RWStructuredBuffer<float4> light;
        RWStructuredBuffer<float4> taken;
        StructuredBuffer<float4> boxes;
        // The corner the ask keeps for each point's rays, a uint a point, since the ask and the
        // trace run as passes apart.
        RWStructuredBuffer<uint> corners;

        // The seen points' places handed to the passes against the eye, as an engine hands them.
        struct BufferPoints : IVisiblePoints
        {
            float3 placeAt(uint index) { return points[index * 2u].xyz - eye; }
            float3 normalAt(uint index) { return points[index * 2u + 1u].xyz; }
            void keepTaken(uint index, float3 value) { taken[index] = float4(value, 1.0); }
            bool seenAt(uint index) { return points[index * 2u].w > 0.0; }
            void keepProbeCorner(uint index, uint corner) { corners[index] = corner; }
            uint probeCornerAt(uint index) { return corners[index]; }
        }

        // A part of a ray meets the nearest box it enters within its interval, or starts within,
        // with the box's light, or leaves the world's cube where it leaves it first, or passes, its
        // start handed against the eye and moved back by the eye among the boxes.
        struct BoxHits : IRayHits
        {
            ProbeRay along(float3 from, float3 way, float start, float end)
            {
                float3 origin = from + eye;
                float3 inv = 1.0 / select(abs(way) < 1e-8, float3(1e-8), way);
                float nearest = end, lit = 0.0;
                for (uint b = 0u; b < boxCount; b++)
                {
                    float4 low = boxes[2u * b], high = boxes[2u * b + 1u];
                    float3 t0 = (low.xyz - origin) * inv, t1 = (high.xyz - origin) * inv;
                    float enter = max(max(min(t0.x, t1.x), min(t0.y, t1.y)), min(t0.z, t1.z));
                    float leave = min(min(max(t0.x, t1.x), max(t0.y, t1.y)), max(t0.z, t1.z));
                    float t = max(enter, start);
                    if (enter <= leave && leave >= start && t < nearest)
                    {
                        nearest = t;
                        lit = low.w;
                    }
                }
                float3 wall = (select(way >= 0.0, float3(64.0), float3(-64.0)) - origin) * inv;
                float leaves = min(wall.x, min(wall.y, wall.z));
                ProbeRay ray;
                ray.carried = 1.0;
                ray.light = float3(0.0);
                ray.t = end;
                ray.ended = RayPast;
                if (nearest < end && nearest <= leaves)
                {
                    ray.ended = RayMet;
                    ray.t = nearest;
                    ray.light = float3(lit);
                }
                else if (leaves < end)
                {
                    ray.ended = RayLeft;
                    ray.t = max(leaves, start);
                }
                return ray;
            }

            // The boxes' faces are exact, so a ray leaving one meets it no more and is traced as
            // along.
            ProbeRay offFace(float3 origin, float3 way, float end) { return along(origin, way, 0.0, end); }

            // The same parts with no light, the module reading their ends alone.
            ProbeRay alongUnlit(float3 origin, float3 way, float start, float end)
            {
                ProbeRay ray = along(origin, way, start, end);
                ray.light = float3(0.0);
                return ray;
            }

            ProbeRay offFaceUnlit(float3 origin, float3 way, float end) { return alongUnlit(origin, way, 0.0, end); }
        }

        struct EvenSky : ISky
        {
            float3 skyAlong(float3 way) { return float3(sky); }
        }

        [shader("compute")]
        [numthreads(64, 1, 1)]
        void computeMain(uint3 id : SV_DispatchThreadID)
        {
            SplitFrame at = { eye, frame };
            SplitStore shape = { slots, spacing, cascades };
            uint index = id.x;
            BufferPoints seen;
            StoreUints store = { uints };
            StoreSums sums = { sumsLight, sumsRays };
            StoreLight kept = { light };
            BoxHits hits;
            EvenSky even;
            NoSplitChanges still;
            if (pass == 0u)
                clearSplitTable(store, at, shape, index);
            else if (pass == 1u)
                keepSplitProbes(store, at, shape, index);
            else if (pass == 2u && index < count)
                askSeenProbes(seen, hits, store, at, shape, index);
            else if (pass == 11u && index < count)
                takeSeenProbes(seen, store, at, shape, index);
            else if (pass == 3u)
                askCascadeProbes(store, at, shape, cascade, index);
            else if (pass == 4u && index < count)
                traceSeenRays(seen, hits, store, sums, kept, at, shape, index, 0u, 0u, 0u, 0u, still);
            else if (pass == 5u)
                keepSplitLight(store, sums, kept, at, shape, index);
            else if (pass == 6u)
                mergeSplitCascade(hits, store, sums, kept, even, at, shape, cascade, index);
            else if (pass == 10u)
                keepSplitFacings(store, kept, shape, index);
            else if (pass == 7u && index < count)
                gatherSurface(hits, store, kept, at, shape, seen, index);
            else if (pass == 8u && index < count)
            {
                // Each point's ray of the frame marched in its parts, two float4 a cascade, the
                // light the part met and how it ended, or where it passed and the march from the
                // point's start met a face within the interval that march's light and 4, then the
                // entry and the way of the cascade's probe the point's finest leads up to, the
                // share the part carries and where it starts, 1 toward the probe's place, 2 at the
                // point's start for a face met on the way to it, 3 for a face met from it to the
                // interval's start, 4 at the point's start for a start of the second cascade lying
                // nearer the point's surface than the point's start and 0 within a quarter spacing
                // of the place, each start taken from the probe's place and raised off the point's
                // surface by the rule the module's splitPartStart states.
                float3 p = seen.placeAt(index), n = seen.normalAt(index);
                float3 way = splitRayWay(n, index, frame);
                float3 origin = splitRayOrigin(at, shape, p, n);
                uint first = 2u * index * shape.cascades;
                int3 cell = splitSeenCell(hits, at, shape, p, origin);
                for (uint c = 0u; c < shape.cascades; c++)
                {
                    uint entry = findSplitProbe(store, shape, splitKey(c, cell));
                    float from = c == 0u ? 0.0 : splitIntervalEnd(shape, c - 1u);
                    float end = splitIntervalEnd(shape, c);
                    float3 start = origin;
                    float moved = 0.0;
                    if (c > 0u && entry != SplitNone)
                    {
                        float spacing = splitSpacing(shape, c);
                        float3 toward = splitPlaceOf(at, shape, c, cell) - 0.5 * (spacing - shape.spacing) - origin;
                        float distance = length(toward);
                        float reach = SplitPartReach * spacing;
                        float3 there = origin + toward * ((distance - reach) / distance);
                        float sunk = dot(origin - there, n);
                        there += n * max(0.0, sunk);
                        float span = length(there - origin);
                        if (distance > reach && c == 1u && sunk > 0.0)
                            moved = 4.0;
                        else if (distance > reach && span > 0.0)
                        {
                            ProbeRay test = hits.along(origin, (there - origin) / span, 0.0, span);
                            ProbeRay stretch = hits.along(there, way, 0.0, from);
                            bool clear = test.ended == RayPast && test.carried >= 1.0;
                            bool open = stretch.ended == RayPast && stretch.carried >= 1.0;
                            start = clear && open ? there : origin;
                            moved = !clear ? 2.0 : !open ? 3.0 : 1.0;
                        }
                    }
                    ProbeRay own = hits.along(origin, way, from, end);
                    ProbeRay part = hits.along(start, way, from, end);
                    bool refused = part.ended == RayPast && own.ended == RayMet;
                    float ended = own.ended == RayCapped ? float(RayCapped) : refused ? 4.0 : float(part.ended);
                    float3 light = refused ? own.light : part.light;
                    taken[first + 2u * c] = float4(light, ended);
                    taken[first + 2u * c + 1u] = float4(entry == SplitNone ? -1.0 : float(entry), float(splitWayOf(c, way)), part.carried, moved);
                    cell = (cell + 1) >> 1;
                }
            }
            else if (pass == 9u && index == 0u)
            {
                SplitStore laid = splitLaidOut(shape);
                taken[0] = float4(float(splitUints(laid)), float(splitLights(laid)), float(splitPoolAt(laid)), float(splitSums(laid)));
            }
        }
        """;

    // A store's buffers kept from frame to frame and the passes of a frame dispatched over them.
    private sealed class Store : IDisposable
    {
        private readonly Shader _shader;
        private readonly ShaderBuffer _points, _uints, _sumsLight, _sumsRays, _light, _taken, _boxes, _corners;
        private readonly int _count;

        public Store(float[] points, float[]? boxes = null)
        {
            _shader = LoadComputeShaderFromMemory(Kernel, "split_store.slang");
            _shader.IsValid.Should().BeTrue("the module's passes compile over the engine's store");
            _count = points.Length / 8;
            // One box out past the world where none is given.
            float[] lit = boxes is { Length: > 0 } ? boxes : [1000, 1000, 1000, 0, 1001, 1001, 1001, 0];
            _points = LoadShaderBuffer<float>(points.Length == 0 ? new float[8] : points);
            _uints = LoadShaderBuffer(4 * Shape.Uints);
            _sumsLight = LoadShaderBuffer(4 * Shape.Sums);
            _sumsRays = LoadShaderBuffer(4 * Shape.Sums);
            _light = LoadShaderBuffer(16 * Shape.Lights);
            _taken = LoadShaderBuffer(16 * TakenCount);
            _boxes = LoadShaderBuffer<float>(lit);
            _corners = LoadShaderBuffer(4 * Math.Max(_count, 1));
            foreach (var (name, buffer) in new[] { ("points", _points), ("uints", _uints), ("sumsLight", _sumsLight), ("sumsRays", _sumsRays),
                ("light", _light), ("taken", _taken), ("boxes", _boxes), ("corners", _corners) })
                SetShaderValueBuffer(_shader, GetShaderLocation(_shader, name), buffer);
            Set("count", _count);
            Set("boxCount", lit.Length / 8);
            SetShaderValue(_shader, GetShaderLocation(_shader, "sky"), 1f);
            Set("slots", Shape.Slots);
            SetShaderValue(_shader, GetShaderLocation(_shader, "spacing"), Shape.Spacing);
            Set("cascades", Shape.Cascades);
        }

        // The float4 the taken buffer holds, a ray traced whole for each point or a place for each
        // entry.
        private int TakenCount => Math.Max(2 * Shape.Cascades * _count, Shape.Entries);

        private void Set(string name, int value) => SetShaderValue(_shader, GetShaderLocation(_shader, name), value);

        public void Run(int pass, Vector3 eye, uint frame, int threads, int cascade = 0)
        {
            Set("pass", pass);
            SetShaderValue(_shader, GetShaderLocation(_shader, "eye"), eye);
            Set("frame", (int)frame);
            Set("cascade", cascade);
            ComputeShaderDispatch(_shader, (threads + 63) / 64, 1, 1);
        }

        // A frame's passes, the table emptied, the probes kept refilled in it, the seen points'
        // probes asked for and given their entries, each cascade's asked for from the one below,
        // and where rays is set the seen points' rays traced into them, their sums kept and merged
        // and the finest probes' light facing each normal kept from the merged light where keep is
        // set.
        public void Frame(Vector3 eye, uint frame, bool rays = false, bool keep = true)
        {
            Run(0, eye, frame, Shape.TableSlots);
            Run(1, eye, frame, Shape.Entries);
            Run(2, eye, frame, _count);
            Run(11, eye, frame, _count);
            for (int c = 0; c + 1 < Shape.Cascades; c++)
                Run(3, eye, frame, Shape.PoolProbes(c), c);
            if (!rays)
                return;
            Run(4, eye, frame, _count);
            if (!keep)
                return;
            Run(5, eye, frame, Shape.OwnLights);
            for (int c = Shape.Cascades - 1; c >= 0; c--)
                Run(6, eye, frame, Shape.CascadeLights(c), c);
            Run(10, eye, frame, Shape.FacingThreads);
        }

        public uint[] Uints()
        {
            var uints = new uint[Shape.Uints];
            ReadShaderBuffer<uint>(_uints, uints);
            return uints;
        }

        // The rays' sums of the first ways, eight uints a way, its light in red, green and blue and
        // the share that left the world from the light's half, then the share let through, the
        // count, the squares and the kept share that left from the rays'.
        public uint[] Sums(int ways)
        {
            var (light, rays) = (new uint[Shape.Sums], new uint[Shape.Sums]);
            ReadShaderBuffer<uint>(_sumsLight, light);
            ReadShaderBuffer<uint>(_sumsRays, rays);
            const int half = SplitStoreShape.SumUints;
            return [.. Enumerable.Range(0, 2 * half * ways).Select(j => j % (2 * half) < half ? light[half * (j / (2 * half)) + j % (2 * half)]
                : rays[half * (j / (2 * half)) + j % (2 * half) - half])];
        }

        public float[] Taken(int pass, Vector3 eye, uint frame)
        {
            Run(pass, eye, frame, Math.Max(_count, 1));
            var taken = new float[4 * TakenCount];
            ReadShaderBuffer<float>(_taken, taken);
            return taken;
        }

        public void Dispose()
        {
            foreach (var buffer in new[] { _points, _uints, _sumsLight, _sumsRays, _light, _taken, _boxes, _corners })
                UnloadShaderBuffer(buffer);
            UnloadShader(_shader);
        }
    }

    // The first uint of the pools, after the counts, each cascade's ages' counts and the finest
    // cascade's seeds' for the frames of even count and of odd, the table of two uints a slot and
    // four slots a finest entry, the asks for seeds kept beside it, the counts of the seeds asked
    // for by their order with the count the finest pool takes past them, and the counts of the seen
    // points' probes by their distance from the eye with the three uints of those refused.
    private static int PoolAt => 33 + 2 * SplitStoreShape.AgeBins * (Shape.Cascades + 1)
        + (2 + SplitStoreShape.AskUints) * Shape.TableSlots + SplitStoreShape.SeedBins + 1 + SplitStoreShape.SeenBins + 3;

    // Each entry's key and the frame it was taken, by key.
    private static Dictionary<uint, (int Entry, uint Taken)> Keys(uint[] uints)
    {
        const int stride = SplitStoreShape.EntryUints;
        return Enumerable.Range(0, Shape.Entries).Where(e => uints[PoolAt + stride * e] != 0)
            .ToDictionary(e => uints[PoolAt + stride * e], e => (e, uints[PoolAt + stride * e + 2]));
    }

    // Where the light of entry's probe of cascade along its way lies, as splitLightAt lays it.
    private static int LightAt(int cascade, int entry, int way) =>
        Enumerable.Range(0, cascade).Sum(Shape.CascadeLights)
        + (entry - Enumerable.Range(0, cascade).Sum(Shape.PoolProbes)) * (SplitStoreShape.BaseWays << 2 * cascade) + way;

    // The inside faces of the module's corridor, from -12 to 12 along it an eighth of a unit apart,
    // the gap in its roof left out.
    private static float[] CorridorFaces()
    {
        var points = new List<(Vector3 Place, Vector3 Normal)>();
        for (int i = 0; i <= 192; i++)
        {
            var x = -12 + i * 0.125f;
            for (int j = 0; j <= 20; j++)
            {
                var z = -1.25f + j * 0.125f;
                points.Add((new(x, 0, z), Vector3.UnitY));
                if (MathF.Abs(x) >= 1)
                    points.Add((new(x, 3.5f, z), -Vector3.UnitY));
            }
            for (int j = 0; j <= 28; j++)
            {
                var y = j * 0.125f;
                points.Add((new(x, y, -1.25f), Vector3.UnitZ));
                points.Add((new(x, y, 1.25f), -Vector3.UnitZ));
            }
        }
        return Floats(points);
    }

    // The corridor's boxes as the module lights them, each sending a twentieth, the lamp in its
    // roof 5 and the floor under its gap 0.6.
    private static readonly float[] CorridorLitBoxes =
    [
        .. new (Vector3 Low, Vector3 High, float Light)[]
        {
            (new(-61, -1, -2.25f), new(61, 0, 2.25f), 0.05f), (new(-61, 0, -2.25f), new(61, 3.5f, -1.25f), 0.05f),
            (new(-61, 0, 1.25f), new(61, 3.5f, 2.25f), 0.05f), (new(-61, 3.5f, -2.25f), new(-1, 4.5f, 2.25f), 0.05f),
            (new(1, 3.5f, -2.25f), new(61, 4.5f, 2.25f), 0.05f), (new(-61, 0, -1.25f), new(-60, 3.5f, 1.25f), 0.05f),
            (new(60, 0, -1.25f), new(61, 3.5f, 1.25f), 0.05f), (new(3, 3.49f, -0.75f), new(4.5f, 3.5f, 0.75f), 5),
            (new(-1, 0, -1.25f), new(1, 0.01f, 1.25f), 0.6f),
        }.SelectMany(b => new[] { b.Low.X, b.Low.Y, b.Low.Z, b.Light, b.High.X, b.High.Y, b.High.Z, 0 }),
    ];

    // The module's closed room eight by four by six, its faces' points a quarter of a unit apart an
    // eighth in from each edge, and its six walls as boxes a unit thick, each sending light.
    private static (float[] Points, float[] Boxes) Room(float light)
    {
        var points = new List<(Vector3 Place, Vector3 Normal)>();
        for (float a = -3.875f; a < 4; a += 0.25f)
            for (float b = -2.875f; b < 3; b += 0.25f)
            {
                points.Add((new(a, 0, b), Vector3.UnitY));
                points.Add((new(a, 4, b), -Vector3.UnitY));
            }
        for (float h = 0.125f; h < 4; h += 0.25f)
        {
            for (float b = -2.875f; b < 3; b += 0.25f)
            {
                points.Add((new(-4, h, b), Vector3.UnitX));
                points.Add((new(4, h, b), -Vector3.UnitX));
            }
            for (float a = -3.875f; a < 4; a += 0.25f)
            {
                points.Add((new(a, h, -3), Vector3.UnitZ));
                points.Add((new(a, h, 3), -Vector3.UnitZ));
            }
        }
        var walls = new (Vector3 Low, Vector3 High)[]
        {
            (new(-5, -1, -4), new(5, 0, 4)), (new(-5, 4, -4), new(5, 5, 4)), (new(-5, 0, -4), new(-4, 4, 4)),
            (new(4, 0, -4), new(5, 4, 4)), (new(-4, 0, -4), new(4, 4, -3)), (new(-4, 0, 3), new(4, 4, 4)),
        };
        return (Floats(points), walls.SelectMany(w => new[] { w.Low.X, w.Low.Y, w.Low.Z, light, w.High.X, w.High.Y, w.High.Z, 0 }).ToArray());
    }

    private static float[] Floats(IEnumerable<(Vector3 Place, Vector3 Normal)> points) =>
        points.SelectMany(p => new[] { p.Place.X, p.Place.Y, p.Place.Z, 1f, p.Normal.X, p.Normal.Y, p.Normal.Z, 0f }).ToArray();

    [NeedsVulkanFact]
    public void The_Device_Lays_Out_The_Store_And_Stands_The_Probes_The_Module_Stands_On_The_CPU()
    {
        // The corridor's faces seen from an eye in it ask for the probes the module's CPU run
        // stands by cascade, each asked for once however many points ask at once on the device,
        // and each cascade's count of probes standing is the count of entries holding a key.
        var points = CorridorFaces();
        var eye = new Vector3(0.3f, 1.5f, 0);
        using var store = new Store(points);
        var layout = store.Taken(9, eye, 1);
        ((int)layout[0], (int)layout[1], (int)layout[2], (int)layout[3]).Should().Be((Shape.Uints, Shape.Lights, PoolAt, Shape.Sums),
            "the store's layout on the device is the library's");
        store.Frame(eye, 1);
        var uints = store.Uints();
        var keys = Keys(uints);
        var counts = Enumerable.Range(0, Shape.Cascades).Select(c => keys.Keys.Count(k => (k >> 27) - 1 == c)).ToArray();
        var standing = Enumerable.Range(0, Shape.Cascades).Select(c => (int)uints[4 * c + 2]).ToArray();
        _output.WriteLine($"the store holds {string.Join(", ", counts)} probes by cascade, {string.Join(", ", standing)} counted standing");
        standing.Should().Equal(counts);
        counts.Should().Equal([1164, 348, 78, 28], "the corridor's points ask for the probes the module's CPU run stands");
    }

    [NeedsVulkanFact]
    public void A_Probe_On_The_Device_Keeps_Its_Entry_While_The_Eye_Walks()
    {
        // The eye walks the corridor in quarter steps, as the module's walk does, and a probe asked
        // for at one step and the next keeps its key, its entry and the frame it was taken. Every
        // probe stands on a grid fixed in the world, so the points ask for the same probes from
        // every step and none is taken after the first, as on the CPU.
        var points = CorridorFaces();
        using var store = new Store(points);
        Dictionary<uint, (int Entry, uint Taken)>? before = null;
        int kept = 0, fresh = 0, moved = 0;
        for (uint frame = 1; frame <= 17; frame++)
        {
            store.Frame(new(-2 + (frame - 1) * 0.25f, 1.5f, 0), frame);
            var keys = Keys(store.Uints());
            if (before is not null)
                foreach (var (key, (entry, taken)) in keys)
                {
                    if (!before.TryGetValue(key, out var was))
                        fresh++;
                    else if (was == (entry, taken))
                        kept++;
                    else
                        moved++;
                }
            before = keys;
        }
        var said = $"over 16 steps of the eye {kept} probes kept their entries, {fresh} were taken and {moved} moved";
        _output.WriteLine(said);
        (kept, fresh, moved).Should().Be((25888, 0, 0), said);
    }

    [NeedsSplitTraceFact]
    public void Each_Part_Of_A_Ray_On_The_Device_Is_Added_Atomically_To_The_Probe_Of_Its_Interval()
    {
        // One frame's rays from the corridor's points in the lit corridor add each part to the
        // probe of the interval it lies in, many threads adding to one way at once, and the sums
        // the device's atomics leave are those the same parts marched apart give, the finest's
        // from the point's start and each above's from the start the module's rule takes toward
        // its probe's place (splitPartStart), the light the part met there, the share it carries
        // where it reached its interval's end and apart from it the share it carries where it left
        // the world, or where it passed and the march from the point's start met a face within the
        // interval that face's light and none let through, and nothing past the part that let none
        // through. A whole ray counts for the module's SplitRayParts, and above the finest its part
        // is added once for each of them. Every part finds its probe and some of the starts above
        // the finest move.
        const uint rayParts = 8;
        var points = CorridorFaces();
        var count = points.Length / 8;
        var eye = new Vector3(0, 1.5f, 0);
        using var store = new Store(points, CorridorLitBoxes);
        store.Frame(eye, 1, rays: true, keep: false);
        var parts = store.Taken(8, eye, 1);
        var got = store.Sums(Shape.OwnLights);
        var expected = new uint[2 * SplitStoreShape.SumUints * Shape.OwnLights];
        var missing = 0;
        var reached = new int[Shape.Cascades];
        var (starts, stopped) = (new int[5], 0);
        static uint Parts(float light) => (uint)(Math.Clamp(light, 0, 16384) * 1024 + 0.5f);
        for (int k = 0; k < count; k++)
            for (int c = 0; c < Shape.Cascades; c++)
            {
                var at = 4 * (2 * Shape.Cascades * k + 2 * c);
                var (ended, entry, way, carried) = ((uint)parts[at + 3], (int)parts[at + 4], (int)parts[at + 5], parts[at + 6]);
                if (ended == 3)
                    break;
                reached[c]++;
                if (c > 0)
                    starts[(int)parts[at + 7]]++;
                if (entry < 0)
                    missing++;
                else
                {
                    var sums = 2 * SplitStoreShape.SumUints * LightAt(c, entry, way);
                    var times = c == 0 ? 1 : rayParts;
                    for (int i = 0; i < 3; i++)
                        expected[sums + i] += times * Parts(parts[at + i]);
                    expected[sums + 3] += ended == 2 ? times * (uint)(Math.Clamp(carried, 0, 1) * 1024 + 0.5f) : 0;
                    expected[sums + 4] += ended == 1 ? times * (uint)(Math.Clamp(carried, 0, 1) * 1024 + 0.5f) : 0;
                    expected[sums + 5] += rayParts;
                }
                stopped += ended == 4 ? 1 : 0;
                if (ended != 1)
                    break;
            }
        var off = Enumerable.Range(0, expected.Length).Count(i => got[i] != expected[i]);
        var said = $"{count} seen points' rays add {reached.Sum()} parts, {string.Join(", ", reached)} reaching each cascade from the finest, "
            + $"those above starting {starts[1]} toward their probe's place, {starts[2]} at the point's start for a face on the way there, "
            + $"{starts[3]} for a face on from there to the interval's start, {starts[4]} of the second cascade's for a start nearer the "
            + $"point's surface and {starts[0]} at it within a quarter spacing of the place, {stopped} passing where the point's own march "
            + $"met a face and taking that march, {missing} parts finding no probe and {off} of the sums' uints off the parts marched apart";
        _output.WriteLine(said);
        (missing, off).Should().Be((0, 0), said);
        reached[Shape.Cascades - 1].Should().BePositive(said);
        starts[1].Should().BePositive(said);
    }

    [NeedsSplitTraceFact]
    public void The_Store_On_The_Device_Gathers_An_Even_Sky_And_A_Closed_Rooms_One_Light()
    {
        // The corridor's points with nothing about them under a sky of 1 gather its irradiance of
        // pi after four frames, and in a closed room whose walls all send 0.3, which a ray's part
        // holds as 307 of 1024, every point gathers pi times that light, each within the module's
        // bound of a ten thousandth.
        var corridor = CorridorFaces();
        var eye = new Vector3(0, 1.5f, 0);
        using (var store = new Store(corridor))
        {
            for (uint frame = 1; frame <= 4; frame++)
                store.Frame(eye, frame, rays: true);
            var taken = store.Taken(7, eye, 4);
            var worst = Enumerable.Range(0, corridor.Length / 8).Max(k => MathF.Abs(taken[4 * k] / MathF.PI - 1));
            _output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{corridor.Length / 8} points under a sky of 1 gather pi times it within {worst:0.000000}"));
            worst.Should().BeLessThan(1e-4f);
        }

        var (points, walls) = Room(0.3f);
        var inRoom = new Vector3(0, 2, 0);
        using (var store = new Store(points, walls))
        {
            for (uint frame = 1; frame <= 4; frame++)
                store.Frame(inRoom, frame, rays: true);
            var held = 307 / 1024f;
            var taken = store.Taken(7, inRoom, 4);
            var worst = Enumerable.Range(0, points.Length / 8).Max(k => MathF.Abs(taken[4 * k] / MathF.PI - held) / held);
            _output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{points.Length / 8} points in the room gather pi times its walls' light within {worst:0.000000} of it"));
            worst.Should().BeLessThan(1e-4f);
        }
    }
}
