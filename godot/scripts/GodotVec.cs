using Godot;
using Spiker.Core.Math;

namespace Spiker.Godot;

public static class GodotVec
{
    public static Vector3 ToGodot(this Vec3 v) => new(v.X, v.Y, v.Z);
    public static Vec3 ToCore(this Vector3 v) => new(v.X, v.Y, v.Z);
}
