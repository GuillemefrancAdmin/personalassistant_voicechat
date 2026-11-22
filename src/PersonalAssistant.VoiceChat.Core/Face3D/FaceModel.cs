using System.Numerics;

namespace PersonalAssistant.VoiceChat.Core.Face3D;

public enum ModelKind { BuiltIn, Vrm0, Vrm1 }

/// <summary>Expression names the face uses (VRM 1.0 preset names; VRM 0.x names are mapped to these).</summary>
public static class Expressions
{
    public const string Aa = "aa", Ih = "ih", Ou = "ou", Ee = "ee", Oh = "oh", Fv = "fv", Blink = "blink";
    public const string LookUp = "lookUp", LookDown = "lookDown", LookLeft = "lookLeft", LookRight = "lookRight";

    /// <summary>The five mouth expressions every model must have.</summary>
    public static readonly string[] Mouth = [Aa, Ih, Ou, Ee, Oh];

    public static readonly string[] All = [Aa, Ih, Ou, Ee, Oh, Fv, Blink, LookUp, LookDown, LookLeft, LookRight];
}

/// <summary>One morph target of one mesh, and how strongly an expression drives it (0–1).</summary>
public readonly record struct MorphBind(int Mesh, int Target, float Weight);

public sealed class ModelNode
{
    public string? Name { get; init; }
    public int Parent { get; init; } = -1;
    public Matrix4x4 Local { get; init; } = Matrix4x4.Identity;
    public int Mesh { get; init; } = -1;
    public int Skin { get; init; } = -1;
}

public sealed class ModelSkin
{
    public required int[] Joints { get; init; }
    public required Matrix4x4[] InverseBind { get; init; }
}

public sealed class ModelPrimitive
{
    public required Vector3[] Positions { get; init; }
    public required Vector3[] Normals { get; init; }
    public Vector2[]? Uvs { get; init; }
    public required int[] Indices { get; init; }
    public int Material { get; init; } = -1;
    /// <summary>Per morph target: position offsets, and normal offsets (null when absent).</summary>
    public Vector3[][] TargetPositions { get; init; } = [];
    public Vector3[]?[] TargetNormals { get; init; } = [];
    /// <summary>Four joint indices (into the skin's joint list) and weights per vertex, or null when unskinned.</summary>
    public int[]? Joints { get; init; }
    public Vector4[]? Weights { get; init; }
}

public sealed class ModelMesh
{
    public string? Name { get; init; }
    public required ModelPrimitive[] Primitives { get; init; }
    public string[] TargetNames { get; init; } = [];
    public float[] DefaultWeights { get; init; } = [];
}

/// <summary>A loaded face model (the built-in head or a VRM avatar), ready to pose and render.</summary>
public sealed class FaceModel
{
    public required ModelKind Kind { get; init; }
    public required ModelNode[] Nodes { get; init; }
    public required ModelMesh[] Meshes { get; init; }
    public required ModelSkin[] Skins { get; init; }
    public required RenderMaterial[] Materials { get; init; }
    public required IReadOnlyDictionary<string, MorphBind[]> Expressions { get; init; }
    public int Head { get; init; } = -1;
    public int Neck { get; init; } = -1;
    public int LeftEye { get; init; } = -1;
    public int RightEye { get; init; } = -1;
    public string? Title { get; init; }
    public string? Author { get; init; }
    public string? License { get; init; }
    public int VertexCount { get; init; }

    /// <summary>VRM 0.x avatars face −Z; everything else faces +Z (glTF's front).</summary>
    public bool FacesMinusZ => Kind == ModelKind.Vrm0;

    public bool Has(string expression) => Expressions.TryGetValue(expression, out var b) && b.Length > 0;
    public bool HasEyeBones => LeftEye >= 0 || RightEye >= 0;
}

/// <summary>A model that cannot be used; <see cref="Exception.Message"/> is the reason, in French, for the user.</summary>
public sealed class ModelLoadException(string reason, Exception? inner = null) : Exception(reason, inner)
{
    public string UserMessage => $"Ce fichier VRM ne peut pas être utilisé : {Message}";
}
