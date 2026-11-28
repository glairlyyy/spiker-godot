using Godot;
using Spiker.Core.Court;

namespace Spiker.Godot;

/// <summary>
/// Procedurally builds the 4v4 court floor, boundary lines, attack lines, net collider, posts, and antennas
/// directly from Spiker.Core.Court.CourtSpec so visuals and physics are always 1:1 in sync.
/// </summary>
public partial class CourtBuilder : Node3D
{
    public CourtSpec Spec { get; private set; } = CourtSpec.Default4v4;

    private Node3D _netVisualPivot = null!;
    private float _netShakeAmp;
    private float _netShakePhase;

    public override void _Ready()
    {
        BuildFloor();
        BuildLines();
        BuildNetAndPosts();
    }

    public void TriggerNetShake(float intensity = 0.14f)
    {
        _netShakeAmp = Mathf.Max(_netShakeAmp, intensity);
        _netShakePhase = 0f;
    }

    public override void _Process(double delta)
    {
        if (_netShakeAmp <= 0.001f || _netVisualPivot == null)
            return;

        float dt = (float)delta;
        _netShakePhase += dt * 42f;
        _netShakeAmp *= MathF.Exp(-dt * 6.5f);

        float offsetZ = MathF.Sin(_netShakePhase) * _netShakeAmp;
        _netVisualPivot.Position = new Vector3(0f, 0f, offsetZ);

        if (_netShakeAmp <= 0.001f)
        {
            _netShakeAmp = 0f;
            _netVisualPivot.Position = Vector3.Zero;
        }
    }

    private void BuildFloor()
    {
        // Outer gym floor with static physics collider
        var floorBody = new StaticBody3D { Name = "FloorBody" };
        floorBody.AddToGroup("court_floor");
        floorBody.PhysicsMaterialOverride = new PhysicsMaterial { Bounce = 0.62f, Friction = 0.55f };

        var floorShape = new CollisionShape3D
        {
            Shape = new BoxShape3D { Size = new Vector3(36f, 0.4f, 44f) },
            Position = new Vector3(0f, -0.2f, 0f)
        };
        floorBody.AddChild(floorShape);

        var outerMesh = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(36f, 0.1f, 44f) },
            Position = new Vector3(0f, -0.05f, 0f),
            MaterialOverride = MakeMat(new Color(0.14f, 0.16f, 0.20f))
        };
        floorBody.AddChild(outerMesh);

        // Inner playable court surface
        var innerMesh = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(Spec.Width, 0.02f, Spec.Length) },
            Position = new Vector3(0f, -0.005f, 0f),
            MaterialOverride = MakeMat(new Color(0.84f, 0.62f, 0.36f))
        };
        floorBody.AddChild(innerMesh);

        AddChild(floorBody);
    }

    private void BuildLines()
    {
        var lineMat = MakeMat(Colors.White);
        float w = Spec.Width;
        float l = Spec.Length;
        float t = 0.05f;
        float y = 0.008f;

        // Sidelines
        AddLine(new Vector3(-Spec.HalfWidth, y, 0f), new Vector3(t, 0.004f, l + t), lineMat);
        AddLine(new Vector3(Spec.HalfWidth, y, 0f), new Vector3(t, 0.004f, l + t), lineMat);
        // Endlines
        AddLine(new Vector3(0f, y, -Spec.HalfLength), new Vector3(w + t, 0.004f, t), lineMat);
        AddLine(new Vector3(0f, y, Spec.HalfLength), new Vector3(w + t, 0.004f, t), lineMat);
        // Center line
        AddLine(new Vector3(0f, y, 0f), new Vector3(w, 0.004f, t), lineMat);
        // Attack lines (3m proportional)
        AddLine(new Vector3(0f, y, -Spec.AttackLineDistance), new Vector3(w, 0.004f, t), lineMat);
        AddLine(new Vector3(0f, y, Spec.AttackLineDistance), new Vector3(w, 0.004f, t), lineMat);
    }

    private void BuildNetAndPosts()
    {
        float netCenterY = Spec.NetHeight - Spec.NetBandHeight * 0.5f;
        float netWidth = Spec.Width + 0.6f;

        var netBody = new StaticBody3D { Name = "NetBody" };
        netBody.AddToGroup("court_net");
        // Soft net absorption: low bounce so balls drop near the net realistically
        netBody.PhysicsMaterialOverride = new PhysicsMaterial { Bounce = 0.25f, Friction = 0.7f };

        netBody.AddChild(new CollisionShape3D
        {
            Shape = new BoxShape3D { Size = new Vector3(netWidth, Spec.NetBandHeight, 0.06f) },
            Position = new Vector3(0f, netCenterY, 0f)
        });

        _netVisualPivot = new Node3D { Name = "NetVisualPivot" };
        netBody.AddChild(_netVisualPivot);

        var netMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.10f, 0.10f, 0.12f, 0.55f),
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha
        };
        _netVisualPivot.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(netWidth, Spec.NetBandHeight, 0.02f) },
            Position = new Vector3(0f, netCenterY, 0f),
            MaterialOverride = netMat
        });

        // White top tape
        _netVisualPivot.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(netWidth, 0.07f, 0.03f) },
            Position = new Vector3(0f, Spec.NetHeight - 0.035f, 0f),
            MaterialOverride = MakeMat(Colors.White)
        });

        AddChild(netBody);

        // Net posts & antennas
        var postMat = MakeMat(new Color(0.22f, 0.24f, 0.28f));
        var antennaMat = MakeMat(new Color(0.92f, 0.20f, 0.18f));
        float postX = Spec.HalfWidth + 0.45f;
        float postH = Spec.NetHeight + 0.15f;

        foreach (float sign in new[] { -1f, 1f })
        {
            AddChild(new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0.045f, BottomRadius = 0.045f, Height = postH },
                Position = new Vector3(sign * postX, postH * 0.5f, 0f),
                MaterialOverride = postMat
            });

            // Antenna on sideline edge of net
            float antH = Spec.NetBandHeight + Spec.AntennaHeightAboveNet;
            AddChild(new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0.012f, BottomRadius = 0.012f, Height = antH },
                Position = new Vector3(sign * Spec.HalfWidth, Spec.NetBottomY + antH * 0.5f, 0f),
                MaterialOverride = antennaMat
            });
        }
    }

    private void AddLine(Vector3 pos, Vector3 size, Material mat)
    {
        AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = size },
            Position = pos,
            MaterialOverride = mat
        });
    }

    private static StandardMaterial3D MakeMat(Color color) => new()
    {
        AlbedoColor = color,
        Roughness = 0.75f
    };
}
