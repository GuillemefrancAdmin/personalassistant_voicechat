// Renders stills of a face model with the app's CPU renderer (Core/Face3D): the neutral face and each mouth shape,
// plus a contact sheet, so the built-in head (or an avatar) can be reviewed without running the app.
//
//   dotnet run --project tools/head-asset/HeadStills -- assets/face/head-female.glb <output folder> [width height]

using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PersonalAssistant.VoiceChat.App.Controls;
using PersonalAssistant.VoiceChat.Core.Face3D;

if (args.Length < 2)
{
    Console.Error.WriteLine("usage: HeadStills <model.glb|.vrm> <output folder> [width height]");
    return 2;
}
var width = args.Length > 2 ? int.Parse(args[2]) : 360;
var height = args.Length > 3 ? int.Parse(args[3]) : 360;
Directory.CreateDirectory(args[1]);

var model = ModelLoader.Load(args[0], WpfTextureDecoder.Instance);
Console.WriteLine($"{ModelLoader.DisplayName(model) ?? Path.GetFileName(args[0])}: {model.Kind}, {model.VertexCount} vertices, "
                  + $"expressions {string.Join(" ", model.Expressions.Keys.Order())}, head {model.Head}, eyes {model.LeftEye}/{model.RightEye}");

// Largest offset of each morph target, per mesh (a target that reaches far is a broken shape).
for (var m = 0; m < model.Meshes.Length; m++)
{
    var mesh = model.Meshes[m];
    var parts = new List<string>();
    for (var t = 0; t < mesh.TargetNames.Length; t++)
    {
        var max = mesh.Primitives.Where(p => t < p.TargetPositions.Length)
            .SelectMany(p => p.TargetPositions[t]).Select(v => v.Length()).DefaultIfEmpty(0).Max();
        parts.Add($"{mesh.TargetNames[t]} {max * 1000:F1}");
    }
    Console.WriteLine($"  mesh {m} {mesh.Name} ({mesh.Primitives.Sum(p => p.Positions.Length)} vertices): max offset mm: {string.Join(", ", parts)}");
}

var poser = new Poser(model);

// --bench W H: average time to pose and to render one frame at that size, as the app's render loop does.
if (args.Length > 4 && args[4] == "--bench")
{
    var bw = int.Parse(args[2]);
    var bh = int.Parse(args[3]);
    var fb = new FrameBuffer(bw, bh);
    var cam = HeadCamera.Frame(poser.FrameCenter, poser.FrameHeight, (float)bw / bh, width: poser.FrameWidth);
    foreach (var threads in new[] { 1, 2, 3, 4, new Rasterizer().Threads }.Distinct())
    {
        var r = new Rasterizer { Threads = threads };
        var l = new Lighting();
        double pose = 0, render = 0;
        var timer = new Stopwatch();
        for (var i = 0; i < 40; i++)
        {
            timer.Restart();
            var batches = poser.Apply(new FacePose { Aa = (i % 10) / 10f, HeadYaw = i % 7 });
            var t1 = timer.Elapsed.TotalMilliseconds;
            fb.Clear();
            r.Render(fb, batches, cam, l);
            var t2 = timer.Elapsed.TotalMilliseconds;
            if (i >= 10) { pose += t1; render += t2 - t1; }
        }
        Console.WriteLine($"{bw}×{bh}, {threads} thread(s): pose {pose / 30:F2} ms, render {render / 30:F2} ms, {r.LastTriangleCount} triangles");
    }
    return 0;
}
var rasterizer = new Rasterizer();
var lighting = new Lighting { RimStrength = 0.45f };
var hi = new FrameBuffer(width * 2, height * 2);
var frame = new FrameBuffer(width, height);
var camera = HeadCamera.Frame(poser.FrameCenter, poser.FrameHeight, (float)width / height, width: poser.FrameWidth);

var shots = new (string Name, FacePose Pose)[]
{
    ("neutral", new FacePose()),
    ("aa", new FacePose { Aa = 1 }),
    ("ih", new FacePose { Ih = 1 }),
    ("ou", new FacePose { Ou = 1 }),
    ("ee", new FacePose { Ee = 1 }),
    ("oh", new FacePose { Oh = 1 }),
    ("fv", new FacePose { Fv = 1 }),
    ("blink", new FacePose { Blink = 1 }),
    ("thinking", new FacePose { GazeYaw = -5, GazePitch = -4, HeadYaw = 5, HeadPitch = 4, HeadRoll = -3 }),
    ("listening", new FacePose { HeadRoll = 4 }),
};

var sheet = new uint[width * height * shots.Length];
var sw = new Stopwatch();
for (var s = 0; s < shots.Length; s++)
{
    sw.Restart();
    hi.Clear(0xFF14141A);
    rasterizer.Render(hi, poser.Apply(shots[s].Pose), camera, lighting);
    hi.DownsampleInto(frame);
    sw.Stop();
    Save(Path.Combine(args[1], $"{shots[s].Name}.png"), frame.Color, width, height);
    for (var y = 0; y < height; y++)
        Array.Copy(frame.Color, y * width, sheet, y * width * shots.Length + s * width, width);
    Console.WriteLine($"{shots[s].Name}: {sw.Elapsed.TotalMilliseconds:F1} ms at {width * 2}×{height * 2}, {rasterizer.LastTriangleCount} triangles");
}
Save(Path.Combine(args[1], "sheet.png"), sheet, width * shots.Length, height);

// Turned as the user does with the mouse (ModelTurn): yaw and pitch in degrees.
var turn = new ModelTurn();
foreach (var (name, yaw, pitch) in new[] { ("turn-right-25", 25f, 0f), ("turn-left-25", -25f, 0f), ("turn-right-45", 45f, 0f), ("turn-left-90", -90f, 0f), ("turn-back-180", 180f, 0f), ("tilt-down-20", 0f, 20f), ("tilt-up-20", 0f, -20f) })
{
    hi.Clear(0xFF14141A);
    var looking = new FacePose();
    FaceRig.LookAtViewer(looking, yaw, pitch);   // the eyes stay on the viewer, as in the app
    rasterizer.Render(hi, turn.Apply(poser.Apply(looking), poser.FrameCenter, yaw, pitch), camera, lighting);
    hi.DownsampleInto(frame);
    Save(Path.Combine(args[1], $"{name}.png"), frame.Color, width, height);
    Console.WriteLine($"{name}: {rasterizer.LastTriangleCount} triangles");
}
return 0;

static void Save(string path, uint[] pixels, int w, int h)
{
    var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, pixels, w * 4);
    var enc = new PngBitmapEncoder();
    enc.Frames.Add(BitmapFrame.Create(bmp));
    using var f = File.Create(path);
    enc.Save(f);
}
