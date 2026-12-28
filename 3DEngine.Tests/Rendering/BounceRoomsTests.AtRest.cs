using System.Globalization;
using FluentAssertions;
using static Engine.E3D;

namespace Engine.Tests.Rendering;

// A light that changes while the split cascades' probes rest, which send too few rays to find the
// change by themselves and take it as the renderer tells it (ToldLights).
public sealed partial class BounceRoomsTests
{
    [NeedsGpuTheory]
    [Trait("Category", "Render")]
    [InlineData(false)]
    [InlineData(true)]
    public void A_Room_At_Rest_Whose_Lamp_Changed_Comes_To_The_Light_Of_One_Started_With_It(bool unseen)
    {
        // The first room at High at 320 by 180 under the split cascades with their probes resting,
        // settled until they rest, then its lamp taken to half its light, by a thousandth a frame,
        // which no frame differs from the one before it by enough to tell, or at once in frames
        // that draw no view, as under a menu. The probes' indirect light is read by 32 parts of
        // the frame as the mean of 16 frames once it settled again, against the room started with
        // the lamp at half its light whose probes never rest. The room lies off by its part
        // furthest from that light by the log of their ratio, over the parts holding more than a
        // fiftieth of the brightest's. Light that falls comes to rest a little over the light it
        // settles to and light that rises a little under it, so two rooms at rest may differ with
        // every change told, and the bound is the twentieth of its light a closed room may lie off
        // at rest.
        const int Wide = 320, Tall = 180, Across = 8, Up = 4, Kept = 16, Settling = 480, Dimming = 693;
        double[] Run(bool changed)
        {
            var config = Config.Default.WithWindow("bounce rooms", Wide, Tall) with { Headless = true, Offscreen = true, Samples = 1, FrameSeconds = 1.0 / 60 };
            UseApp(new App(config).AddPlugin(new DefaultPlugins()));
            SetSceneField(3, 0.15f, 2);
            SetGlobalIllumination(GlobalIllumination.High);
            var settings = GetApp().World.Resource<GlobalIlluminationSettings>();
            (settings.Term, settings.SplitRest) = (1, changed);
            var rooms = new Rooms();
            var camera = Rooms.Views[0];
            var renderer = GetApp().World.Resource<Engine.Renderer>();
            var device = (GraphicsDevice)renderer.Context.Graphics!;
            void Frame(bool drawn = true)
            {
                BeginDrawing();
                ClearBackground(Color.Black);
                if (drawn)
                {
                    BeginMode3D(camera);
                    rooms.Draw(camera);
                    EndMode3D();
                }
                EndDrawing();
            }
            void Light(float share) => SetLightColor(rooms.Lamp, Rooms.LampColor, Rooms.LampIntensity * share);
            Light(changed ? 1 : 0.5f);
            for (int frame = 0; frame < SceneFieldPlan.SettleFrames + Settling; frame++) Frame();
            if (changed)
            {
                if (!unseen)
                    for (int frame = 1; frame <= Dimming; frame++)
                    {
                        Light(MathF.Pow(0.5f, frame / (float)Dimming));
                        Frame();
                    }
                Light(0.5f);
                for (int frame = 0; frame < 4; frame++) Frame(drawn: !unseen);
                for (int frame = 0; frame < Settling; frame++) Frame();
            }
            var parts = new double[Across * Up];
            for (int f = 0; f < Kept; f++)
            {
                Frame();
                var light = device.ReadFloats(renderer.RenderWorld.TryGet<BloomRenderer>()!.SceneLight!.ColorView.Image);
                for (int y = 0; y < Tall; y++)
                    for (int x = 0; x < Wide; x++)
                    {
                        var p = (y * Wide + x) * 4;
                        parts[y * Up / Tall * Across + x * Across / Wide] += 0.2126 * light[p] + 0.7152 * light[p + 1] + 0.0722 * light[p + 2];
                    }
            }
            rooms.Dispose();
            CloseWindow();
            UseApp(null);
            return parts;
        }

        var (target, came) = (Run(changed: false), Run(changed: true));
        var shown = Enumerable.Range(0, target.Length).Where(i => target[i] > 0.02 * target.Max()).ToArray();
        var off = shown.Max(i => Math.Abs(Math.Log(Math.Max(came[i], 1e-9) / target[i])));
        var said = string.Create(CultureInfo.InvariantCulture, $"the room whose lamp changed lies {off:0.0000} off the light of one started with it whose probes never rest, {came.Sum() / target.Sum():0.0000} of it in all");
        output.WriteLine(said);
        off.Should().BeLessThan(0.05, said);
    }
}
