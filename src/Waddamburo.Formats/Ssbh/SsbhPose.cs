using System.Numerics;

namespace Waddamburo.Formats.Ssbh;

/// <summary>Evaluates a skeleton's world matrices (row-vector, System.Numerics) at an animation frame.</summary>
public sealed class SsbhPose
{
    private readonly SsbhSkeleton _skeleton;
    private readonly (Vector3 Scale, Quaternion Rotation, Vector3 Translation)[] _bind;
    private readonly Vector3[] _scales;

    public SsbhPose(SsbhSkeleton skeleton)
    {
        _skeleton = skeleton;
        _bind = skeleton.Bones.Select(static bone =>
            Matrix4x4.Decompose(bone.Local, out var s, out var r, out var t) ? (s, r, t) : (Vector3.One, Quaternion.Identity, bone.Local.Translation)).ToArray();
        _scales = new Vector3[skeleton.Bones.Length];
    }

    /// <summary>
    /// For each bone, the animation's track (by bone name) or its bind transform. Bones with
    /// CompensateScale do not inherit their parent's scale (Maya segment scale compensation: the
    /// Don limbs' thickness chain would otherwise multiply up).
    /// </summary>
    public void Evaluate(SsbhAnimation? animation, float frame, Span<Matrix4x4> world)
    {
        var bones = _skeleton.Bones;
        for (var index = 0; index < bones.Length; index++)
        {
            var bone = bones[index];
            var (scale, rotation, translation) = _bind[index];
            var compensate = false;
            if (animation?.Track(bone.Name) is { } track)
            {
                if (track.Scale is { } s) scale = toVector3(s.Sample(frame));
                if (track.Rotate is { } r) rotation = Quaternion.Normalize(toQuaternion(r.Sample(frame)));
                if (track.Translate is { } t) translation = toVector3(t.Sample(frame));
                compensate = track.CompensateScale;
            }
            _scales[index] = scale;
            var local = Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(rotation);
            if (compensate && bone.Parent >= 0)
                local *= Matrix4x4.CreateScale(Vector3.One / _scales[bone.Parent]);
            local.Translation = translation;
            world[index] = bone.Parent >= 0 ? local * world[bone.Parent] : local;
        }
    }

    private static Vector3 toVector3(Vector4 value) => new(value.X, value.Y, value.Z);

    private static Quaternion toQuaternion(Vector4 value) => new(value.X, value.Y, value.Z, value.W);
}
