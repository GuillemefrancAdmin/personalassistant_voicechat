using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using PersonalAssistant.VoiceChat.Core.Face3D;

namespace PersonalAssistant.VoiceChat.Core.Tests;

/// <summary>Writes small glTF binaries for the tests: accessors are appended to one buffer, and the JSON is built by the
/// test, so VRM extensions can be written exactly as the specifications describe them.</summary>
internal sealed class GlbWriter
{
    private readonly MemoryStream _bin = new();
    private readonly JsonArray _views = new();
    private readonly JsonArray _accessors = new();

    public int View(byte[] bytes)
    {
        Align();
        var offset = (int)_bin.Length;
        _bin.Write(bytes);
        _views.Add(new JsonObject { ["buffer"] = 0, ["byteOffset"] = offset, ["byteLength"] = bytes.Length });
        return _views.Count - 1;
    }

    public int Floats(float[] data, string type, bool minMax = false)
    {
        var bytes = new byte[data.Length * 4];
        Buffer.BlockCopy(data, 0, bytes, 0, bytes.Length);
        var comps = type switch { "SCALAR" => 1, "VEC2" => 2, "VEC3" => 3, "VEC4" => 4, "MAT4" => 16, _ => throw new ArgumentException(type) };
        var acc = new JsonObject { ["bufferView"] = View(bytes), ["componentType"] = 5126, ["count"] = data.Length / comps, ["type"] = type };
        if (minMax)
        {
            var min = new JsonArray();
            var max = new JsonArray();
            for (var c = 0; c < comps; c++)
            {
                var vals = data.Where((_, i) => i % comps == c).ToArray();
                min.Add(vals.Min());
                max.Add(vals.Max());
            }
            acc["min"] = min;
            acc["max"] = max;
        }
        _accessors.Add(acc);
        return _accessors.Count - 1;
    }

    public int Vec3(Vector3[] v, bool minMax = false) => Floats(v.SelectMany(p => new[] { p.X, p.Y, p.Z }).ToArray(), "VEC3", minMax);

    public int Indices(int[] idx)
    {
        var bytes = new byte[idx.Length * 4];
        Buffer.BlockCopy(idx, 0, bytes, 0, bytes.Length);
        _accessors.Add(new JsonObject { ["bufferView"] = View(bytes), ["componentType"] = 5125, ["count"] = idx.Length, ["type"] = "SCALAR" });
        return _accessors.Count - 1;
    }

    public int Joints(byte[] joints4)
    {
        _accessors.Add(new JsonObject { ["bufferView"] = View(joints4), ["componentType"] = 5121, ["count"] = joints4.Length / 4, ["type"] = "VEC4" });
        return _accessors.Count - 1;
    }

    private void Align()
    {
        while (_bin.Length % 4 != 0) _bin.WriteByte(0);
    }

    public byte[] Build(JsonObject gltf)
    {
        Align();
        gltf["asset"] ??= new JsonObject { ["version"] = "2.0" };
        gltf["buffers"] = new JsonArray(new JsonObject { ["byteLength"] = _bin.Length });
        gltf["bufferViews"] = _views;
        gltf["accessors"] = _accessors;
        var json = Encoding.UTF8.GetBytes(gltf.ToJsonString());
        var jsonLen = (json.Length + 3) / 4 * 4;
        var bin = _bin.ToArray();
        using var o = new MemoryStream();
        using var w = new BinaryWriter(o);
        w.Write(0x46546C67u);
        w.Write(2u);
        w.Write((uint)(12 + 8 + jsonLen + 8 + bin.Length));
        w.Write((uint)jsonLen);
        w.Write(0x4E4F534Au);
        w.Write(json);
        for (var i = json.Length; i < jsonLen; i++) w.Write((byte)' ');
        w.Write((uint)bin.Length);
        w.Write(0x004E4942u);
        w.Write(bin);
        return o.ToArray();
    }
}

internal sealed class FakeDecoder : ITextureDecoder
{
    public int Calls;
    public DecodedImage? Decode(ReadOnlySpan<byte> bytes)
    {
        Calls++;
        return new DecodedImage(2, 2, [0xFFFFFFFF, 0xFFFFFFFF, 0xFFFFFFFF, 0xFFFFFFFF]);
    }
}

/// <summary>A small rigged bust: a shoulder quad on the root joint, a face quad on the head joint (child of the
/// neck), two eye nodes, seven morph targets (each moves the face's first vertex down by 1 cm × its number + 1).</summary>
internal static class TestModels
{
    public const int Root = 0, Neck = 1, Head = 2, Body = 3, LeftEye = 4, RightEye = 5;
    public static readonly string[] Targets = ["aa", "ih", "ou", "ee", "oh", "blink", "fv"];

    public static readonly Vector3[] Positions =
    [
        new(-0.2f, 1.0f, 0), new(0.2f, 1.0f, 0), new(0.2f, 1.2f, 0), new(-0.2f, 1.2f, 0),
        new(-0.08f, 1.55f, 0.1f), new(0.08f, 1.55f, 0.1f), new(0.08f, 1.75f, 0.1f), new(-0.08f, 1.75f, 0.1f),
    ];

    public static Vector3 TargetOffset(int k) => new(0, -0.01f * (k + 1), 0);

    public static JsonObject Gltf(GlbWriter w, bool skinned = true, string[]? targetNames = null, int targets = 7)
    {
        var pos = w.Vec3(Positions, minMax: true);
        var nrm = w.Vec3(Enumerable.Repeat(Vector3.UnitZ, 8).ToArray());
        var uv = w.Floats(new float[16], "VEC2");
        var idx = w.Indices([0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7]);
        var tgts = new JsonArray();
        for (var k = 0; k < targets; k++)
        {
            var d = new Vector3[8];
            d[4] = TargetOffset(k);
            tgts.Add(new JsonObject { ["POSITION"] = w.Vec3(d, minMax: true) });
        }
        var attrs = new JsonObject { ["POSITION"] = pos, ["NORMAL"] = nrm, ["TEXCOORD_0"] = uv };
        if (skinned)
        {
            attrs["JOINTS_0"] = w.Joints([0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2, 0, 0, 0, 2, 0, 0, 0, 2, 0, 0, 0, 2, 0, 0, 0]);
            attrs["WEIGHTS_0"] = w.Floats(Enumerable.Range(0, 8).SelectMany(_ => new[] { 1f, 0, 0, 0 }).ToArray(), "VEC4");
        }
        var mesh = new JsonObject
        {
            ["name"] = "bust",
            ["primitives"] = new JsonArray(new JsonObject { ["attributes"] = attrs, ["indices"] = idx, ["material"] = 0 }),
        };
        if (targets > 0) mesh["primitives"]![0]!["targets"] = tgts;
        if (targetNames is not null) mesh["extras"] = new JsonObject { ["targetNames"] = new JsonArray(targetNames.Select(n => (JsonNode)n!).ToArray()) };

        var image = w.View("not really a png"u8.ToArray());
        var gltf = new JsonObject
        {
            ["scene"] = 0,
            ["scenes"] = new JsonArray(new JsonObject { ["nodes"] = new JsonArray(Root, Body) }),
            ["nodes"] = new JsonArray(
                new JsonObject { ["name"] = "root", ["children"] = new JsonArray(Neck) },
                new JsonObject { ["name"] = "neck", ["translation"] = new JsonArray(0, 1.4, 0), ["children"] = new JsonArray(Head) },
                new JsonObject { ["name"] = "head", ["translation"] = new JsonArray(0, 0.1, 0), ["children"] = new JsonArray(LeftEye, RightEye) },
                skinned ? new JsonObject { ["name"] = "body", ["mesh"] = 0, ["skin"] = 0 } : new JsonObject { ["name"] = "body", ["mesh"] = 0 },
                new JsonObject { ["name"] = "eye.L", ["translation"] = new JsonArray(0.03, 0.15, 0.08) },
                new JsonObject { ["name"] = "eye.R", ["translation"] = new JsonArray(-0.03, 0.15, 0.08) }),
            ["meshes"] = new JsonArray(mesh),
            ["materials"] = new JsonArray(new JsonObject
            {
                ["pbrMetallicRoughness"] = new JsonObject { ["baseColorTexture"] = new JsonObject { ["index"] = 0 } },
            }),
            ["textures"] = new JsonArray(new JsonObject { ["source"] = 0 }),
            ["images"] = new JsonArray(new JsonObject { ["bufferView"] = image, ["mimeType"] = "image/png" }),
        };
        if (skinned)
        {
            // Inverse bind matrices: the inverse of each joint's world translation (row-major order of System.Numerics
            // equals glTF's column-major layout of the same matrix).
            float[] Ibm(float y) { var m = Matrix4x4.CreateTranslation(0, -y, 0); return [m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24, m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44]; }
            var ibm = w.Floats([.. Ibm(0), .. Ibm(1.4f), .. Ibm(1.5f)], "MAT4");
            gltf["skins"] = new JsonArray(new JsonObject { ["joints"] = new JsonArray(Root, Neck, Head), ["inverseBindMatrices"] = ibm });
        }
        return gltf;
    }

    public static byte[] BuiltIn(bool skinned = true)
    {
        var w = new GlbWriter();
        var g = Gltf(w, skinned, Targets);
        g["asset"] = new JsonObject
        {
            ["version"] = "2.0",
            ["extras"] = new JsonObject { ["title"] = "Tête intégrée", ["author"] = "MakeHuman", ["license"] = "CC0" },
        };
        return w.Build(g);
    }

    public static byte[] Vrm1(string[]? expressions = null)
    {
        expressions ??= ["aa", "ih", "ou", "ee", "oh", "blink"];
        var w = new GlbWriter();
        var g = Gltf(w, targetNames: ["Fcl_A", "Fcl_I", "Fcl_U", "Fcl_E", "Fcl_O", "Fcl_Blink", "Fcl_Other"]);
        var preset = new JsonObject();
        foreach (var e in expressions)
            preset[e] = new JsonObject
            {
                ["morphTargetBinds"] = new JsonArray(new JsonObject { ["node"] = Body, ["index"] = Array.IndexOf(Targets, e), ["weight"] = 1.0 }),
            };
        g["extensionsUsed"] = new JsonArray("VRMC_vrm");
        g["extensions"] = new JsonObject
        {
            ["VRMC_vrm"] = new JsonObject
            {
                ["specVersion"] = "1.0",
                ["meta"] = new JsonObject { ["name"] = "Aiko", ["authors"] = new JsonArray("Studio K"), ["licenseUrl"] = "https://vrm.dev/licenses/1.0/" },
                ["humanoid"] = new JsonObject
                {
                    ["humanBones"] = new JsonObject
                    {
                        ["head"] = new JsonObject { ["node"] = Head }, ["neck"] = new JsonObject { ["node"] = Neck },
                        ["leftEye"] = new JsonObject { ["node"] = LeftEye }, ["rightEye"] = new JsonObject { ["node"] = RightEye },
                    },
                },
                ["expressions"] = new JsonObject { ["preset"] = preset },
            },
        };
        return w.Build(g);
    }

    public static byte[] Vrm0()
    {
        var w = new GlbWriter();
        var g = Gltf(w);
        var groups = new JsonArray();
        foreach (var (name, preset, k) in new[] { ("A", "a", 0), ("I", "i", 1), ("U", "u", 2), ("E", "e", 3), ("O", "o", 4), ("Blink", "blink", 5) })
            groups.Add(new JsonObject
            {
                ["name"] = name, ["presetName"] = preset,
                ["binds"] = new JsonArray(new JsonObject { ["mesh"] = 0, ["index"] = k, ["weight"] = 100 }),
            });
        g["extensionsUsed"] = new JsonArray("VRM");
        g["extensions"] = new JsonObject
        {
            ["VRM"] = new JsonObject
            {
                ["meta"] = new JsonObject { ["title"] = "Aiko", ["author"] = "Studio K", ["licenseName"] = "CC_BY" },
                ["humanoid"] = new JsonObject
                {
                    ["humanBones"] = new JsonArray(
                        new JsonObject { ["bone"] = "head", ["node"] = Head }, new JsonObject { ["bone"] = "neck", ["node"] = Neck },
                        new JsonObject { ["bone"] = "leftEye", ["node"] = LeftEye }, new JsonObject { ["bone"] = "rightEye", ["node"] = RightEye }),
                },
                ["blendShapeMaster"] = new JsonObject { ["blendShapeGroups"] = groups },
            },
        };
        return w.Build(g);
    }
}

public class ModelLoaderTests
{
    [Fact]
    public void Vrm_1_and_0_files_give_the_same_mouth_expressions_meta_and_bones()
    {
        var decoder = new FakeDecoder();
        var v1 = ModelLoader.Load(TestModels.Vrm1(), decoder);
        var v0 = ModelLoader.Load(TestModels.Vrm0(), decoder);
        Assert.Equal(ModelKind.Vrm1, v1.Kind);
        Assert.Equal(ModelKind.Vrm0, v0.Kind);
        foreach (var m in new[] { v1, v0 })
        {
            for (var k = 0; k < 5; k++)
                Assert.Equal([new MorphBind(0, k, 1f)], m.Expressions[Expressions.Mouth[k]]);
            Assert.Equal([new MorphBind(0, 5, 1f)], m.Expressions[Expressions.Blink]);
            Assert.Equal("Aiko", m.Title);
            Assert.Equal("Studio K", m.Author);
            Assert.Equal("Aiko — Studio K", ModelLoader.DisplayName(m));
            Assert.Equal(TestModels.Head, m.Head);
            Assert.Equal(TestModels.Neck, m.Neck);
            Assert.Equal(TestModels.LeftEye, m.LeftEye);
            Assert.Equal(TestModels.RightEye, m.RightEye);
            Assert.Equal(8, m.VertexCount);
            Assert.Single(m.Skins);
            Assert.Equal(7, m.Meshes[0].Primitives[0].TargetPositions.Length);
            Assert.NotNull(m.Materials[0].Texture);
        }
        Assert.True(v0.FacesMinusZ);
        Assert.False(v1.FacesMinusZ);
        Assert.Equal(2, decoder.Calls);   // one image per file, decoded once
    }

    [Fact]
    public void A_plain_gltf_with_named_targets_gives_the_built_in_mapping()
    {
        var m = ModelLoader.Load(TestModels.BuiltIn(), new FakeDecoder());
        Assert.Equal(ModelKind.BuiltIn, m.Kind);
        for (var k = 0; k < TestModels.Targets.Length; k++)
            Assert.Equal([new MorphBind(0, k, 1f)], m.Expressions[TestModels.Targets[k]]);
        Assert.True(m.Has(Expressions.Fv));
        Assert.Equal("Tête intégrée", m.Title);
        Assert.Equal("MakeHuman", m.Author);
        Assert.Equal("CC0", m.License);
        Assert.Equal(TestModels.Head, m.Head);
        Assert.Equal(TestModels.LeftEye, m.LeftEye);
    }

    [Fact]
    public void Weights_of_VRM_0_binds_are_scaled_from_percent()
    {
        var m = ModelLoader.Load(TestModels.Vrm0(), new FakeDecoder());
        Assert.All(m.Expressions.Values.SelectMany(b => b), b => Assert.InRange(b.Weight, 0, 1));
    }
}

public class ModelValidationTests
{
    private const string Prefix = "Ce fichier VRM ne peut pas être utilisé : ";

    private static ModelLoadException Fails(Func<FaceModel> load) => Assert.Throws<ModelLoadException>(load);

    [Fact]
    public void A_missing_file_is_refused()
    {
        var e = Fails(() => ModelLoader.Load(Path.Combine(Path.GetTempPath(), "nope-" + Guid.NewGuid() + ".vrm"), new FakeDecoder()));
        Assert.Equal(Prefix + "le fichier est introuvable.", e.UserMessage);
    }

    [Fact]
    public void A_file_that_is_not_gltf_is_refused()
    {
        var e = Fails(() => ModelLoader.Load("hello, this is a text file"u8.ToArray(), new FakeDecoder()));
        Assert.Equal(Prefix + "ce n'est pas un fichier VRM ou glTF binaire.", e.UserMessage);
    }

    [Fact]
    public void A_damaged_file_is_refused()
    {
        var bytes = TestModels.Vrm1();
        var cut = bytes.Take(bytes.Length - 200).ToArray();
        var e = Fails(() => ModelLoader.Load(cut, new FakeDecoder()));
        Assert.StartsWith(Prefix + "le fichier est abîmé", e.UserMessage);
    }

    [Fact]
    public void A_file_over_200_MB_is_refused_before_reading()
    {
        var path = Path.Combine(Path.GetTempPath(), "big-" + Guid.NewGuid() + ".vrm");
        try
        {
            using (var f = File.Create(path)) f.SetLength(ModelLoader.MaxFileBytes + 1);
            var e = Fails(() => ModelLoader.Load(path, new FakeDecoder()));
            Assert.Equal(Prefix + "le fichier dépasse 200 Mo.", e.UserMessage);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void A_model_over_500000_vertices_is_refused()
    {
        var w = new GlbWriter();
        var pos = w.Floats(new float[(ModelLoader.MaxVertices + 1) * 3], "VEC3", minMax: false);
        var g = new JsonObject
        {
            ["meshes"] = new JsonArray(new JsonObject { ["primitives"] = new JsonArray(new JsonObject { ["attributes"] = new JsonObject { ["POSITION"] = pos } }) }),
            ["nodes"] = new JsonArray(new JsonObject { ["mesh"] = 0 }),
        };
        var e = Fails(() => ModelLoader.Load(w.Build(g), new FakeDecoder()));
        Assert.Equal(Prefix + "le modèle a trop de sommets (500 001, au plus 500 000).", e.UserMessage);
    }

    [Fact]
    public void Missing_mouth_expressions_are_named()
    {
        var e = Fails(() => ModelLoader.Load(TestModels.Vrm1(["aa", "ih", "blink"]), new FakeDecoder()));
        Assert.Equal(Prefix + "il manque les expressions de bouche ou, ee, oh.", e.UserMessage);
    }

    [Fact]
    public void A_gltf_without_any_mouth_expression_is_not_an_avatar()
    {
        var w = new GlbWriter();
        var e = Fails(() => ModelLoader.Load(w.Build(TestModels.Gltf(w, targets: 0)), new FakeDecoder()));
        Assert.Equal(Prefix + "ce n'est pas un avatar VRM (aucune expression de bouche).", e.UserMessage);
    }

    [Fact]
    public void A_missing_blink_is_accepted_and_only_turns_blinking_off()
    {
        var m = ModelLoader.Load(TestModels.Vrm1(["aa", "ih", "ou", "ee", "oh"]), new FakeDecoder());
        Assert.False(m.Has(Expressions.Blink));
        Assert.True(Expressions.Mouth.All(m.Has));
    }
}

public class BuiltInHeadTests
{
    private static string AssetPath(string file)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var p = Path.Combine(dir.FullName, "assets", "face", file);
            if (File.Exists(p)) return p;
        }
        throw new FileNotFoundException($"assets/face/{file} not found above the test folder");
    }

    [Theory]
    [InlineData("head-female.glb")]
    [InlineData("head-male.glb")]
    public void The_head_and_both_shoulders_are_inside_the_card(string file)
    {
        var poser = new Poser(ModelLoader.Load(AssetPath(file), new FakeDecoder()));
        const float aspect = 560f / 440f;          // the record card's face view
        var cam = HeadCamera.Frame(poser.FrameCenter, poser.FrameHeight, aspect, width: poser.FrameWidth);
        var viewProjection = cam.View * cam.Projection;
        // Everything from just below the neck's base up (head, neck, shoulders) projects inside the image.
        var shoulderLine = poser.FrameCenter.Y - 0.1f * poser.FrameHeight;
        var upper = poser.Apply(new FacePose()).SelectMany(b => b.Positions.ToArray()).Where(v => v.Y >= shoulderLine).ToList();
        Assert.NotEmpty(upper);
        foreach (var v in upper)
        {
            var c = System.Numerics.Vector4.Transform(new System.Numerics.Vector4(v, 1), viewProjection);
            Assert.InRange(c.X / c.W, -1f, 1f);
            Assert.InRange(c.Y / c.W, -1f, 1f);
        }
        // And the shoulders are really there: at that line the body is far wider than a neck (about 0.06 m each side).
        var shoulders = upper.Where(v => v.Y < shoulderLine + 0.03f).Max(v => MathF.Abs(v.X - poser.FrameCenter.X));
        Assert.True(shoulders > 0.12f, $"half-width at the shoulder line {shoulders:F3} m");
    }

    [Theory]
    [InlineData("head-female.glb", "Tête intégrée (femme)")]
    [InlineData("head-male.glb", "Tête intégrée (homme)")]
    public void Each_bundled_head_has_every_expression_and_bone_and_its_credits(string file, string title)
    {
        var m = ModelLoader.Load(AssetPath(file), new FakeDecoder());
        Assert.Equal(ModelKind.BuiltIn, m.Kind);
        foreach (var e in Expressions.All) Assert.True(m.Has(e), $"missing {e}");
        Assert.True(m.Head >= 0 && m.Neck >= 0 && m.LeftEye >= 0 && m.RightEye >= 0);
        Assert.Equal("CC0 1.0", m.License);
        Assert.Equal(title, m.Title);
        var triangles = m.Meshes.SelectMany(x => x.Primitives).Sum(p => p.Indices.Length / 3);
        Assert.InRange(triangles, 1000, 45_000);
        // A bust: the top is part of the model.
        Assert.Contains(m.Meshes, x => x.Name is { } n && n.Contains("suit", StringComparison.OrdinalIgnoreCase));
        Assert.InRange(m.Materials.Count(x => x.Texture is not null), 1, 8);

        // It poses: the framing is a human head (metres) and an open mouth moves vertices.
        var poser = new Poser(m);
        Assert.InRange(poser.FrameHeight, 0.35f, 0.7f);   // head to upper chest, in metres
        Assert.InRange(poser.FrameWidth, 0.12f, 0.35f);   // the head and hair side to side
        var rest = poser.Apply(new FacePose()).Select(b => b.Positions.ToArray()).ToList();
        var open = poser.Apply(new FacePose { Aa = 1 });
        var moved = open.Select((b, i) => b.Positions.Zip(rest[i]).Max(z => System.Numerics.Vector3.Distance(z.First, z.Second))).Max();
        Assert.InRange(moved, 0.005f, 0.05f);
    }
}
