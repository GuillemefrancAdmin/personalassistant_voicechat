using System.Numerics;
using System.Globalization;
using System.Text.Json;
using SharpGLTF.Schema2;
using SharpGLTF.Validation;

namespace PersonalAssistant.VoiceChat.Core.Face3D;

/// <summary>Reads the built-in head (a glTF binary whose morph targets are named after the expressions) and VRM
/// avatars (VRM 0.x and 1.0, which are glTF binaries with a VRM extension). Geometry, materials, textures and skins
/// come from SharpGLTF; the VRM extension and the names in <c>extras</c> are read from the file's JSON chunk.
/// Nothing in the file is run and nothing it references outside itself is fetched.</summary>
public static class ModelLoader
{
    public const long MaxFileBytes = 200L * 1024 * 1024;
    public const int MaxVertices = 500_000;

    private const uint GlbMagic = 0x46546C67; // "glTF"
    private const uint JsonChunk = 0x4E4F534A; // "JSON"

    public static FaceModel Load(string path, ITextureDecoder decoder)
    {
        FileInfo info;
        try
        {
            info = new FileInfo(path);
            if (!info.Exists) throw new ModelLoadException("le fichier est introuvable.");
        }
        catch (ModelLoadException) { throw; }
        catch (Exception e) { throw new ModelLoadException("le fichier est introuvable.", e); }
        if (info.Length > MaxFileBytes) throw new ModelLoadException("le fichier dépasse 200 Mo.");
        byte[] bytes;
        try { bytes = File.ReadAllBytes(path); }
        catch (Exception e) { throw new ModelLoadException("le fichier ne peut pas être lu.", e); }
        return Load(bytes, decoder);
    }

    public static FaceModel Load(byte[] bytes, ITextureDecoder decoder)
    {
        if (bytes.LongLength > MaxFileBytes) throw new ModelLoadException("le fichier dépasse 200 Mo.");
        using var json = ReadJsonChunk(bytes);
        ModelRoot root;
        try
        {
            root = ModelRoot.ReadGLB(new MemoryStream(bytes, writable: false), new ReadSettings { Validation = ValidationMode.Skip });
        }
        catch (Exception e)
        {
            throw new ModelLoadException("le fichier est abîmé ou n'est pas un modèle glTF valide.", e);
        }

        var vertexCount = root.LogicalMeshes.SelectMany(m => m.Primitives)
            .Sum(p => p.GetVertexAccessor("POSITION")?.Count ?? 0);
        if (vertexCount > MaxVertices)
            throw new ModelLoadException($"le modèle a trop de sommets ({Count(vertexCount)}, au plus {Count(MaxVertices)}).");

        var doc = json.RootElement;
        var kind = doc.TryGetProperty("extensions", out var ext) && ext.TryGetProperty("VRMC_vrm", out _) ? ModelKind.Vrm1
            : doc.TryGetProperty("extensions", out ext) && ext.TryGetProperty("VRM", out _) ? ModelKind.Vrm0
            : ModelKind.BuiltIn;

        var nodes = root.LogicalNodes.Select(n => new ModelNode
        {
            Name = n.Name,
            Parent = n.VisualParent?.LogicalIndex ?? -1,
            Local = n.LocalMatrix,
            Mesh = n.Mesh?.LogicalIndex ?? -1,
            Skin = n.Skin?.LogicalIndex ?? -1,
        }).ToArray();

        var skins = root.LogicalSkins.Select(s =>
        {
            var joints = new int[s.JointsCount];
            var ibm = new Matrix4x4[s.JointsCount];
            for (var i = 0; i < s.JointsCount; i++)
            {
                var (joint, inverseBind) = s.GetJoint(i);
                joints[i] = joint.LogicalIndex;
                ibm[i] = inverseBind;
            }
            return new ModelSkin { Joints = joints, InverseBind = ibm };
        }).ToArray();

        var textures = new Dictionary<int, Texture?>();
        var materials = root.LogicalMaterials.Select(m => ReadMaterial(m, decoder, textures)).ToArray();

        var meshJson = doc.TryGetProperty("meshes", out var mj) ? mj : default;
        var meshes = root.LogicalMeshes.Select(m => ReadMesh(m, meshJson)).ToArray();

        var model = new FaceModel
        {
            Kind = kind,
            Nodes = nodes,
            Meshes = meshes,
            Skins = skins,
            Materials = materials,
            Expressions = kind switch
            {
                ModelKind.Vrm1 => Vrm1Expressions(doc, nodes),
                ModelKind.Vrm0 => Vrm0Expressions(doc),
                _ => NamedExpressions(meshes),
            },
            VertexCount = vertexCount,
        };
        model = WithHumanoidAndMeta(model, doc, kind, nodes);

        var missing = Expressions.Mouth.Where(e => !model.Has(e)).ToArray();
        if (missing.Length > 0)
            throw new ModelLoadException(kind == ModelKind.BuiltIn && missing.Length == Expressions.Mouth.Length
                ? "ce n'est pas un avatar VRM (aucune expression de bouche)."
                : $"il manque les expressions de bouche {string.Join(", ", missing)}.");
        return model;
    }

    private static JsonDocument ReadJsonChunk(byte[] bytes)
    {
        if (bytes.Length < 20 || BitConverter.ToUInt32(bytes, 0) != GlbMagic)
            throw new ModelLoadException("ce n'est pas un fichier VRM ou glTF binaire.");
        var length = (int)BitConverter.ToUInt32(bytes, 12);
        var type = BitConverter.ToUInt32(bytes, 16);
        if (type != JsonChunk || length <= 0 || 20L + length > bytes.Length)
            throw new ModelLoadException("le fichier est abîmé ou n'est pas un modèle glTF valide.");
        try
        {
            return JsonDocument.Parse(new ReadOnlyMemory<byte>(bytes, 20, length));
        }
        catch (JsonException e)
        {
            throw new ModelLoadException("le fichier est abîmé ou n'est pas un modèle glTF valide.", e);
        }
    }

    private static RenderMaterial ReadMaterial(Material m, ITextureDecoder decoder, Dictionary<int, Texture?> cache)
    {
        var channel = m.FindChannel("BaseColor");
        var color = channel?.Color ?? Vector4.One;
        Texture? texture = null;
        var image = channel?.Texture?.PrimaryImage;
        if (image is not null)
        {
            if (!cache.TryGetValue(image.LogicalIndex, out texture))
            {
                try
                {
                    var decoded = decoder.Decode(image.Content.Content.Span);
                    texture = decoded is null ? null : Texture.FromImage(decoded);
                }
                catch (Exception) { texture = null; }
                cache[image.LogicalIndex] = texture;
            }
        }
        return new RenderMaterial
        {
            BaseColor = color,
            Texture = texture,
            Alpha = m.Alpha switch
            {
                SharpGLTF.Schema2.AlphaMode.MASK => AlphaMode.Mask,
                SharpGLTF.Schema2.AlphaMode.BLEND => AlphaMode.Blend,
                _ => AlphaMode.Opaque,
            },
            AlphaCutoff = m.AlphaCutoff,
            DoubleSided = m.DoubleSided,
        };
    }

    private static ModelMesh ReadMesh(Mesh mesh, JsonElement meshesJson)
    {
        var prims = new List<ModelPrimitive>();
        foreach (var p in mesh.Primitives)
        {
            if (p.DrawPrimitiveType != PrimitiveType.TRIANGLES) continue;
            var posAcc = p.GetVertexAccessor("POSITION");
            if (posAcc is null) continue;
            var pos = posAcc.AsVector3Array().ToArray();
            var nrm = p.GetVertexAccessor("NORMAL")?.AsVector3Array().ToArray() ?? ComputeNormals(pos, p.GetTriangleIndices());
            var uv = p.GetVertexAccessor("TEXCOORD_0")?.AsVector2Array().ToArray();
            var idx = p.GetTriangleIndices().SelectMany(t => new[] { t.A, t.B, t.C }).ToArray();
            var tp = new Vector3[p.MorphTargetsCount][];
            var tn = new Vector3[]?[p.MorphTargetsCount];
            for (var i = 0; i < p.MorphTargetsCount; i++)
            {
                var acc = p.GetMorphTargetAccessors(i);
                tp[i] = acc.TryGetValue("POSITION", out var a) ? a.AsVector3Array().ToArray() : new Vector3[pos.Length];
                tn[i] = acc.TryGetValue("NORMAL", out var n) ? n.AsVector3Array().ToArray() : null;
            }
            int[]? joints = null;
            Vector4[]? weights = null;
            var jAcc = p.GetVertexAccessor("JOINTS_0");
            var wAcc = p.GetVertexAccessor("WEIGHTS_0");
            if (jAcc is not null && wAcc is not null)
            {
                var j4 = jAcc.AsVector4Array();
                joints = new int[pos.Length * 4];
                for (var i = 0; i < pos.Length; i++)
                {
                    var j = j4[i];
                    joints[i * 4] = (int)j.X;
                    joints[i * 4 + 1] = (int)j.Y;
                    joints[i * 4 + 2] = (int)j.Z;
                    joints[i * 4 + 3] = (int)j.W;
                }
                weights = wAcc.AsVector4Array().ToArray();
            }
            prims.Add(new ModelPrimitive
            {
                Positions = pos, Normals = nrm, Uvs = uv, Indices = idx,
                Material = p.Material?.LogicalIndex ?? -1,
                TargetPositions = tp, TargetNormals = tn,
                Joints = joints, Weights = weights,
            });
        }

        string[] names = [];
        if (meshesJson.ValueKind == JsonValueKind.Array && mesh.LogicalIndex < meshesJson.GetArrayLength())
        {
            var mj = meshesJson[mesh.LogicalIndex];
            if (mj.TryGetProperty("extras", out var extras) && extras.ValueKind == JsonValueKind.Object
                && extras.TryGetProperty("targetNames", out var tn) && tn.ValueKind == JsonValueKind.Array)
                names = tn.EnumerateArray().Select(e => e.ValueKind == JsonValueKind.String ? e.GetString() ?? "" : "").ToArray();
        }
        return new ModelMesh
        {
            Name = mesh.Name,
            Primitives = prims.ToArray(),
            TargetNames = names,
            DefaultWeights = mesh.MorphWeights?.ToArray() ?? [],
        };
    }

    private static Vector3[] ComputeNormals(Vector3[] pos, IEnumerable<(int A, int B, int C)> tris)
    {
        var n = new Vector3[pos.Length];
        foreach (var (a, b, c) in tris)
        {
            var f = Vector3.Cross(pos[b] - pos[a], pos[c] - pos[a]);
            n[a] += f;
            n[b] += f;
            n[c] += f;
        }
        for (var i = 0; i < n.Length; i++) n[i] = n[i].LengthSquared() > 0 ? Vector3.Normalize(n[i]) : Vector3.UnitZ;
        return n;
    }

    /// <summary>Built-in head: each morph target whose name is an expression name drives that expression fully.</summary>
    private static Dictionary<string, MorphBind[]> NamedExpressions(ModelMesh[] meshes)
    {
        var map = new Dictionary<string, List<MorphBind>>(StringComparer.Ordinal);
        for (var m = 0; m < meshes.Length; m++)
        for (var t = 0; t < meshes[m].TargetNames.Length; t++)
        {
            var name = Expressions.All.FirstOrDefault(e => string.Equals(e, meshes[m].TargetNames[t], StringComparison.OrdinalIgnoreCase));
            if (name is null) continue;
            if (!map.TryGetValue(name, out var list)) map[name] = list = new();
            list.Add(new MorphBind(m, t, 1f));
        }
        return map.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray());
    }

    private static Dictionary<string, MorphBind[]> Vrm1Expressions(JsonElement doc, ModelNode[] nodes)
    {
        var map = new Dictionary<string, MorphBind[]>(StringComparer.Ordinal);
        var vrm = doc.GetProperty("extensions").GetProperty("VRMC_vrm");
        if (!vrm.TryGetProperty("expressions", out var ex) || !ex.TryGetProperty("preset", out var preset) || preset.ValueKind != JsonValueKind.Object)
            return map;
        foreach (var e in preset.EnumerateObject())
        {
            var name = Expressions.All.FirstOrDefault(n => n == e.Name);
            if (name is null || !e.Value.TryGetProperty("morphTargetBinds", out var binds) || binds.ValueKind != JsonValueKind.Array) continue;
            var list = new List<MorphBind>();
            foreach (var b in binds.EnumerateArray())
            {
                var node = Int(b, "node");
                var index = Int(b, "index");
                if (node < 0 || node >= nodes.Length || nodes[node].Mesh < 0 || index < 0) continue;
                list.Add(new MorphBind(nodes[node].Mesh, index, Math.Clamp(Float(b, "weight", 1f), 0, 1)));
            }
            if (list.Count > 0) map[name] = list.ToArray();
        }
        return map;
    }

    private static readonly Dictionary<string, string> Vrm0Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["a"] = Expressions.Aa, ["i"] = Expressions.Ih, ["u"] = Expressions.Ou, ["e"] = Expressions.Ee, ["o"] = Expressions.Oh,
        ["blink"] = Expressions.Blink, ["lookup"] = Expressions.LookUp, ["lookdown"] = Expressions.LookDown,
        ["lookleft"] = Expressions.LookLeft, ["lookright"] = Expressions.LookRight,
    };

    private static Dictionary<string, MorphBind[]> Vrm0Expressions(JsonElement doc)
    {
        var map = new Dictionary<string, MorphBind[]>(StringComparer.Ordinal);
        var vrm = doc.GetProperty("extensions").GetProperty("VRM");
        if (!vrm.TryGetProperty("blendShapeMaster", out var master) || !master.TryGetProperty("blendShapeGroups", out var groups)
            || groups.ValueKind != JsonValueKind.Array)
            return map;
        foreach (var g in groups.EnumerateArray())
        {
            var preset = Str(g, "presetName");
            if (preset is null || !Vrm0Names.TryGetValue(preset, out var name))
            {
                var label = Str(g, "name");
                if (label is null || !Vrm0Names.TryGetValue(label, out name)) continue;
            }
            if (map.ContainsKey(name) || !g.TryGetProperty("binds", out var binds) || binds.ValueKind != JsonValueKind.Array) continue;
            var list = new List<MorphBind>();
            foreach (var b in binds.EnumerateArray())
            {
                var mesh = Int(b, "mesh");
                var index = Int(b, "index");
                if (mesh < 0 || index < 0) continue;
                list.Add(new MorphBind(mesh, index, Math.Clamp(Float(b, "weight", 100f) / 100f, 0, 1)));
            }
            if (list.Count > 0) map[name] = list.ToArray();
        }
        return map;
    }

    private static FaceModel WithHumanoidAndMeta(FaceModel m, JsonElement doc, ModelKind kind, ModelNode[] nodes)
    {
        int head = -1, neck = -1, leftEye = -1, rightEye = -1;
        string? title = null, author = null, license = null;
        int Valid(int n) => n >= 0 && n < nodes.Length ? n : -1;

        if (kind == ModelKind.Vrm1)
        {
            var vrm = doc.GetProperty("extensions").GetProperty("VRMC_vrm");
            if (vrm.TryGetProperty("humanoid", out var h) && h.TryGetProperty("humanBones", out var bones) && bones.ValueKind == JsonValueKind.Object)
            {
                int Bone(string name) => bones.TryGetProperty(name, out var b) ? Valid(Int(b, "node")) : -1;
                head = Bone("head"); neck = Bone("neck"); leftEye = Bone("leftEye"); rightEye = Bone("rightEye");
            }
            if (vrm.TryGetProperty("meta", out var meta))
            {
                title = Str(meta, "name");
                if (meta.TryGetProperty("authors", out var authors) && authors.ValueKind == JsonValueKind.Array)
                    author = string.Join(", ", authors.EnumerateArray().Where(a => a.ValueKind == JsonValueKind.String).Select(a => a.GetString()));
                license = Str(meta, "licenseUrl");
            }
        }
        else if (kind == ModelKind.Vrm0)
        {
            var vrm = doc.GetProperty("extensions").GetProperty("VRM");
            if (vrm.TryGetProperty("humanoid", out var h) && h.TryGetProperty("humanBones", out var bones) && bones.ValueKind == JsonValueKind.Array)
                foreach (var b in bones.EnumerateArray())
                {
                    var node = Valid(Int(b, "node"));
                    switch (Str(b, "bone"))
                    {
                        case "head": head = node; break;
                        case "neck": neck = node; break;
                        case "leftEye": leftEye = node; break;
                        case "rightEye": rightEye = node; break;
                    }
                }
            if (vrm.TryGetProperty("meta", out var meta))
            {
                title = Str(meta, "title");
                author = Str(meta, "author");
                license = Str(meta, "licenseName");
            }
        }
        else
        {
            if (doc.TryGetProperty("asset", out var asset) && asset.TryGetProperty("extras", out var extras) && extras.ValueKind == JsonValueKind.Object)
            {
                title = Str(extras, "title");
                author = Str(extras, "author");
                license = Str(extras, "license");
            }
            int ByName(params string[] names)
            {
                for (var i = 0; i < nodes.Length; i++)
                    if (nodes[i].Name is { } n && names.Any(x => string.Equals(x, n, StringComparison.OrdinalIgnoreCase))) return i;
                return -1;
            }
            head = ByName("head");
            neck = ByName("neck", "neck01", "neck_01");
            leftEye = ByName("eye.L", "eye_l", "leftEye", "lefteye");
            rightEye = ByName("eye.R", "eye_r", "rightEye", "righteye");
        }

        return new FaceModel
        {
            Kind = m.Kind, Nodes = m.Nodes, Meshes = m.Meshes, Skins = m.Skins, Materials = m.Materials,
            Expressions = m.Expressions, VertexCount = m.VertexCount,
            Head = head, Neck = neck, LeftEye = leftEye, RightEye = rightEye,
            Title = Blank(title), Author = Blank(author), License = Blank(license),
        };
    }

    private static string Count(int n) =>
        n.ToString("N0", CultureInfo.GetCultureInfo("fr-FR")).Replace(' ', ' ').Replace(' ', ' ');

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static int Int(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : -1;

    private static float Float(JsonElement e, string name, float fallback) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetSingle() : fallback;

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    /// <summary>"Title — Author", the title alone, or null when the model has no title (the caller shows the file name).</summary>
    public static string? DisplayName(FaceModel m) =>
        m.Title is null ? null : m.Author is null ? m.Title : $"{m.Title} — {m.Author}";
}
