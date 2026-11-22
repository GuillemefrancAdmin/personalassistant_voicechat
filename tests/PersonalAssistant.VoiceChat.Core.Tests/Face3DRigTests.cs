using System.Numerics;
using PersonalAssistant.VoiceChat.Core.Face;
using PersonalAssistant.VoiceChat.Core.Face3D;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public class FaceRigTests
{
    private const double Frame = 1.0 / 30;

    private static MouthSnapshot Say(Viseme v, float open = 0.8f) => new(v, open, AssistantRecent: true, UserAudio: false);

    private static double Run(FaceRig rig, double from, double seconds, MouthSnapshot mouth, FaceState state)
    {
        var t = from;
        for (var end = from + seconds; t < end - 1e-9; t += Frame) rig.Update(t + Frame, mouth, state);
        return t;
    }

    [Theory]
    [InlineData(Viseme.A, "aa")]
    [InlineData(Viseme.E, "ee")]
    [InlineData(Viseme.I, "ih")]
    [InlineData(Viseme.O, "oh")]
    [InlineData(Viseme.U, "ou")]
    public void Each_shape_gives_its_expression(Viseme shape, string expression)
    {
        var rig = new FaceRig();
        rig.Update(0, MouthSnapshot.Silent, FaceState.Idle);
        Run(rig, 0, 0.3, Say(shape), FaceState.Speaking);
        foreach (var e in new[] { "aa", "ee", "ih", "oh", "ou", "fv" })
        {
            if (e == expression) Assert.InRange(rig.Pose.Mouth(e), 0.8f, 0.9f);
            else Assert.True(rig.Pose.Mouth(e) < 0.01f, $"{e} = {rig.Pose.Mouth(e)}");
        }
    }

    [Fact]
    public void F_V_is_fv_on_the_built_in_head_and_a_light_ih_on_avatars()
    {
        var avatar = new FaceRig { HasFv = false };
        var builtIn = new FaceRig { HasFv = true };
        foreach (var r in new[] { avatar, builtIn })
        {
            r.Update(0, MouthSnapshot.Silent, FaceState.Idle);
            Run(r, 0, 0.3, Say(Viseme.FV), FaceState.Speaking);
        }
        Assert.InRange(avatar.Pose.Ih, 0.28f, 0.31f);
        Assert.True(avatar.Pose.Fv < 0.01f);
        Assert.InRange(builtIn.Pose.Fv, 0.75f, 0.81f);
        Assert.True(builtIn.Pose.Ih < 0.01f);
    }

    [Fact]
    public void A_closed_snapshot_brings_every_mouth_weight_under_a_tenth_within_a_tenth_of_a_second()
    {
        foreach (var shape in new[] { Viseme.A, Viseme.E, Viseme.I, Viseme.O, Viseme.U, Viseme.FV })
        {
            var rig = new FaceRig { HasFv = true };
            rig.Update(0, MouthSnapshot.Silent, FaceState.Idle);
            var t = Run(rig, 0, 0.5, Say(shape, 1f), FaceState.Speaking);
            Run(rig, t, 0.1, MouthSnapshot.Silent, FaceState.Speaking);
            foreach (var e in new[] { "aa", "ee", "ih", "oh", "ou", "fv" })
                Assert.True(rig.Pose.Mouth(e) < 0.1f, $"{shape}: {e} = {rig.Pose.Mouth(e)}");
        }
    }

    [Fact]
    public void A_replayed_question_keeps_the_lips_still()
    {
        var rig = new FaceRig();
        rig.Update(0, MouthSnapshot.Silent, FaceState.Idle);
        Run(rig, 0, 0.3, new MouthSnapshot(Viseme.A, 0.9f, false, UserAudio: true), FaceState.Listening);
        Assert.True(rig.Pose.Aa < 0.01f);
    }

    [Fact]
    public void Thinking_tilts_the_head_and_keeps_the_eyes_on_the_viewer()
    {
        var rig = new FaceRig();
        rig.Update(0, MouthSnapshot.Silent, FaceState.Idle);
        Run(rig, 0, 1.5, MouthSnapshot.Silent, FaceState.Thinking);
        Assert.True(rig.Pose.HeadYaw > 4 && rig.Pose.HeadRoll < -2, $"head {rig.Pose.HeadYaw} {rig.Pose.HeadRoll}");
        Assert.Equal(-rig.Pose.HeadYaw, rig.Pose.GazeYaw, 4);
        Assert.Equal(-rig.Pose.HeadPitch, rig.Pose.GazePitch, 4);
    }

    [Fact]
    public void The_eyes_always_cancel_the_head_movement()
    {
        var rig = new FaceRig(seed: 5);
        for (var t = 0.0; t < 15; t += Frame)
        {
            var p = rig.Update(t, MouthSnapshot.Silent, t < 5 ? FaceState.Idle : t < 10 ? FaceState.Thinking : FaceState.Speaking);
            Assert.Equal(-p.HeadYaw, p.GazeYaw, 4);
            Assert.Equal(-p.HeadPitch, p.GazePitch, 4);
        }
    }

    [Fact]
    public void The_eyes_follow_the_viewer_when_the_head_is_turned_up_to_their_limit()
    {
        var p = new FacePose { HeadYaw = 2, HeadPitch = 1 };
        FaceRig.LookAtViewer(p, 20, 10);
        Assert.Equal(-22, p.GazeYaw, 4);      // turned to the viewer's right: the eyes look back left
        Assert.Equal(9, p.GazePitch, 4);      // tilted forward: the eyes look up
        FaceRig.LookAtViewer(p, 350, 0);      // 350° is 10° to the left
        Assert.Equal(8, p.GazeYaw, 4);
        FaceRig.LookAtViewer(p, 120, -60);    // too far: the eyes stop at their limit
        Assert.Equal(-FaceRig.MaxEyeYaw, p.GazeYaw, 4);
        Assert.Equal(-FaceRig.MaxEyePitch, p.GazePitch, 4);
    }

    [Fact]
    public void Listening_turns_the_head_to_the_camera_with_a_slight_tilt()
    {
        var rig = new FaceRig();
        rig.Update(0, MouthSnapshot.Silent, FaceState.Idle);
        var t = Run(rig, 0, 5.3, MouthSnapshot.Silent, FaceState.Thinking);   // looking aside first
        Run(rig, t, 1.5, MouthSnapshot.Silent, FaceState.Listening);
        Assert.InRange(rig.Pose.HeadYaw, -0.5f, 0.5f);
        Assert.InRange(rig.Pose.HeadPitch, -0.5f, 0.5f);
        Assert.InRange(rig.Pose.GazeYaw, -0.5f, 0.5f);
        Assert.InRange(rig.Pose.HeadRoll, 3.5f, 4.1f);
    }

    [Fact]
    public void Idle_blinks_every_three_to_six_seconds()
    {
        var rig = new FaceRig(seed: 3);
        var blinks = 0;
        var closed = false;
        for (var t = 0.0; t < 60; t += Frame)
        {
            var p = rig.Update(t, MouthSnapshot.Silent, FaceState.Idle);
            if (p.Blink > 0.5f && !closed) blinks++;
            closed = p.Blink > 0.5f;
        }
        Assert.InRange(blinks, 10, 20);
    }

    [Fact]
    public void With_animations_off_there_is_no_blink_sway_or_drift_but_states_still_show()
    {
        var rig = new FaceRig { Animations = false };
        for (var t = 0.0; t < 20; t += Frame)
        {
            var p = rig.Update(t, MouthSnapshot.Silent, FaceState.Idle);
            Assert.Equal(0, p.Blink);
            Assert.Equal(0, p.HeadPitch);
            Assert.Equal(0, p.HeadYaw);
            Assert.Equal(0, p.GazeYaw);
            Assert.Equal(0, p.GazePitch);
        }
        Run(rig, 20, 1.5, MouthSnapshot.Silent, FaceState.Thinking);
        Assert.True(rig.Pose.HeadRoll < -2);
    }
}

public class PoserTests
{
    private static FaceModel Load(byte[] bytes) => ModelLoader.Load(bytes, new FakeDecoder());

    private static Vector3[] Positions(IReadOnlyList<RenderBatch> batches) => batches[0].Positions.ToArray();

    [Fact]
    public void Rotating_the_head_moves_head_vertices_and_not_shoulder_vertices()
    {
        var poser = new Poser(Load(TestModels.BuiltIn()));
        var rest = Positions(poser.Apply(new FacePose()));
        for (var i = 0; i < 8; i++) Assert.True(Vector3.Distance(rest[i], TestModels.Positions[i]) < 1e-5f, $"rest {i}");
        var turned = Positions(poser.Apply(new FacePose { HeadYaw = 30 }));
        for (var i = 0; i < 4; i++) Assert.True(Vector3.Distance(turned[i], rest[i]) < 1e-5f, $"shoulder {i} moved");
        for (var i = 4; i < 8; i++) Assert.True(Vector3.Distance(turned[i], rest[i]) > 0.02f, $"face {i} did not move");
        // Positive yaw turns the face towards the head's left (+X).
        var faceCentre = (turned[4] + turned[5] + turned[6] + turned[7]) / 4;
        Assert.True(faceCentre.X > 0.02f);
    }

    [Fact]
    public void An_expression_weight_of_one_moves_vertices_by_the_target_offsets()
    {
        var poser = new Poser(Load(TestModels.BuiltIn()));
        var rest = Positions(poser.Apply(new FacePose()));
        var aa = Positions(poser.Apply(new FacePose { Aa = 1 }));
        var blink = Positions(poser.Apply(new FacePose { Blink = 1 }));
        Assert.True(Vector3.Distance(aa[4], rest[4] + TestModels.TargetOffset(0)) < 1e-5f);
        Assert.True(Vector3.Distance(blink[4], rest[4] + TestModels.TargetOffset(5)) < 1e-5f);
        for (var i = 0; i < 8; i++)
            if (i != 4) Assert.True(Vector3.Distance(aa[i], rest[i]) < 1e-6f);
        var half = Positions(poser.Apply(new FacePose { Oh = 0.5f }));
        Assert.True(Vector3.Distance(half[4], rest[4] + TestModels.TargetOffset(4) * 0.5f) < 1e-5f);
    }

    [Fact]
    public void An_unskinned_model_turns_around_its_head_pivot()
    {
        var poser = new Poser(Load(TestModels.BuiltIn(skinned: false)));
        Assert.True(Vector3.Distance(poser.Pivot, new Vector3(0, 1.5f, 0)) < 1e-5f);
        var turned = Positions(poser.Apply(new FacePose { HeadYaw = 90 }));
        // (-0.08, 1.55, 0.1) turned 90° about the pivot's vertical axis.
        Assert.True(Vector3.Distance(turned[4], new Vector3(0.1f, 1.55f, 0.08f)) < 1e-4f, turned[4].ToString());
        Assert.True(Vector3.Distance(turned[0], new Vector3(0, 1.0f, 0.2f)) < 1e-4f, turned[0].ToString());
    }

    [Fact]
    public void A_VRM_0_avatar_is_turned_to_face_the_camera()
    {
        var poser = new Poser(Load(TestModels.Vrm0()));
        var rest = Positions(poser.Apply(new FacePose()));
        Assert.True(Vector3.Distance(rest[4], new Vector3(0.08f, 1.55f, -0.1f)) < 1e-5f);
        // The pose is in face space: a point behind the head pivot (this test face is at −Z after the turn) moves to
        // −X with a positive yaw, as it would on any model.
        var turned = Positions(poser.Apply(new FacePose { HeadYaw = 30 }));
        Assert.True((turned[4].X + turned[5].X) / 2 < (rest[4].X + rest[5].X) / 2 - 0.02f);
    }

    [Fact]
    public void The_framing_is_a_bust_from_the_neck_bone()
    {
        var poser = new Poser(Load(TestModels.BuiltIn()));
        // Neck bone at 1.4 m, top at 1.75 m: down to 1.4 − 0.9 × 0.35 = 1.085 m (the model goes down to 1.0 m).
        Assert.InRange(poser.FrameHeight, 0.664f, 0.666f);
        Assert.InRange(poser.FrameCenter.Y, 1.417f, 1.418f);
        // Width: the head above the neck's base (±0.08 m); the wider "shoulders" at 1.2 m may leave the frame.
        Assert.InRange(poser.FrameWidth, 0.159f, 0.161f);
    }

    [Fact]
    public void The_bust_framing_stops_at_the_lowest_vertex()
    {
        var poser = new Poser(WithNeck(Load(TestModels.BuiltIn()), TestModels.Head)); // a "neck" at 1.5 m: 1.5 − 0.9 × 0.25 = 1.275 m
        Assert.InRange(poser.FrameHeight, 0.474f, 0.476f);
        var low = new Poser(WithNeck(Load(TestModels.BuiltIn()), TestModels.Root));   // at 0 m: far below the model, so its lowest point
        Assert.InRange(poser.FrameCenter.Y, 1.51f, 1.52f);
        Assert.InRange(low.FrameHeight, 0.749f, 0.751f);
    }

    [Fact]
    public void Without_a_neck_bone_the_framing_is_the_head_and_neck_as_before()
    {
        var poser = new Poser(WithNeck(Load(TestModels.BuiltIn()), -1));
        // Head bone at 1.5 m, top of the model at 1.75 m: from 1.3625 to 1.75 m.
        Assert.InRange(poser.FrameHeight, 0.38f, 0.39f);
        Assert.InRange(poser.FrameCenter.Y, 1.55f, 1.56f);
    }

    private static FaceModel WithNeck(FaceModel model, int neck)
    {
        typeof(FaceModel).GetProperty(nameof(FaceModel.Neck))!.SetValue(model, neck);
        return model;
    }

    [Fact]
    public void The_camera_backs_off_to_fit_the_width_too()
    {
        var tall = HeadCamera.Frame(Vector3.Zero, 1f, 1.5f);
        var wide = HeadCamera.Frame(Vector3.Zero, 1f, 1.5f, width: 3f);   // 3 / 1.5 = 2 > 1: twice as far
        Assert.InRange(wide.Position.Z / tall.Position.Z, 1.99f, 2.01f);
        var narrow = HeadCamera.Frame(Vector3.Zero, 1f, 1.5f, width: 1f);
        Assert.Equal(tall.Position, narrow.Position);
    }
}

public class ModelTurnTests
{
    private static RenderBatch Point(Vector3 p, Vector3 n) =>
        new([p, p, p], [n, n, n], null, [0, 1, 2], new RenderMaterial());

    [Fact]
    public void No_turn_returns_the_batches_unchanged()
    {
        var batches = new[] { Point(new(0, 0, 1), Vector3.UnitZ) };
        Assert.Same(batches, new ModelTurn().Apply(batches, Vector3.Zero, 0, 0));
    }

    [Fact]
    public void Yaw_turns_the_face_to_the_viewers_right_about_the_centre()
    {
        var center = new Vector3(0, 1.5f, 0);
        var src = Point(center + new Vector3(0, 0, 0.1f), Vector3.UnitZ);
        var turned = new ModelTurn().Apply([src], center, 90, 0)[0];
        Assert.Equal(0.1f, turned.Positions[0].X, 4);
        Assert.Equal(1.5f, turned.Positions[0].Y, 4);
        Assert.Equal(0f, turned.Positions[0].Z, 4);
        Assert.Equal(1f, turned.Normals![0].X, 4);
        // The source arrays are untouched.
        Assert.Equal(center + new Vector3(0, 0, 0.1f), src.Positions[0]);
        Assert.Equal(Vector3.UnitZ, src.Normals![0]);
    }

    [Fact]
    public void Pitch_brings_the_top_of_the_head_toward_the_viewer_and_is_limited()
    {
        var top = Point(new Vector3(0, 1, 0), Vector3.UnitY);
        var t = new ModelTurn();
        var tilted = t.Apply([top], Vector3.Zero, 0, 30)[0].Positions[0];
        Assert.True(tilted.Z > 0.49f && tilted.Z < 0.51f, $"z {tilted.Z}");
        var limited = t.Apply([top], Vector3.Zero, 0, 80)[0].Positions[0];
        Assert.Equal(MathF.Sin(ModelTurn.MaxPitchDegrees * MathF.PI / 180), limited.Z, 4);
    }
}
