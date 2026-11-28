using System;
using System.Collections.Generic;
using Godot;

namespace CaissaGame.Presentation.Characters;

/// <summary>
/// Presents approved Zero poses as a real 3D silhouette with morph targets.
/// The host supplies the registered pose's texture solely as a stable pose ID;
/// no sprite is drawn. Initialization returns false if the model or any
/// approved pose target is missing. All calls must run on Godot's main thread.
/// </summary>
public partial class Zero3DPoseRenderer : Node3D, IPoseRenderer
{
    private const string ModelPath = "res://assets/models/zero_3d_poses.glb";
    private readonly List<MeshInstance3D> _meshes = new();
    private readonly List<Dictionary<string, int>> _indices = new();
    private readonly Dictionary<string, float> _weights = new(StringComparer.Ordinal);
    private Dictionary<string, float> _start = new(StringComparer.Ordinal);
    private string _target = "neutral_1";
    private double _duration;
    private double _elapsed;
    private bool _initialized;

    public bool IsBusy => _initialized && _elapsed < _duration;
    /// <summary>The most recently requested approved pose, for diagnostics.</summary>
    public string TargetPoseId => _target;
    /// <summary>Return the applied weight for an approved pose, or -1 for an unknown ID.</summary>
    public float PoseWeight(string id) => _weights.GetValueOrDefault(id, -1f);

    /// <summary>Load and validate every approved morph; returns false on missing resources or targets.</summary>
    public bool Initialize(CharacterPoseRegistry registry)
    {
        var model = GD.Load<PackedScene>(ModelPath)?.Instantiate<Node3D>();
        if (model is null) { GD.PushError($"zero-3d: missing model {ModelPath}"); return false; }
        AddChild(model);
        CollectMeshes(model, _meshes);
        if (_meshes.Count == 0) { GD.PushError("zero-3d: model has no meshes"); return false; }
        var silhouette = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoColor = new Color(0.003f, 0.004f, 0.008f),
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        foreach (var mesh in _meshes)
        {
            if (mesh.Mesh is not ArrayMesh geometry) { GD.PushError("zero-3d: mesh is not an ArrayMesh"); return false; }
            var targets = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < geometry.GetBlendShapeCount(); i++)
                targets[geometry.GetBlendShapeName(i).ToString()] = i;
            foreach (var pose in registry.Poses)
                if (pose.PoseId != "neutral_1" && !targets.ContainsKey(pose.PoseId))
                { GD.PushError($"zero-3d: missing morph {pose.PoseId} on {mesh.Name}"); return false; }
            _indices.Add(targets);
            mesh.MaterialOverride = silhouette;
            mesh.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        }
        foreach (var pose in registry.Poses) _weights[pose.PoseId] = 0f;
        _initialized = true;
        GD.Print($"zero-3d: meshes={_meshes.Count} poses={registry.Poses.Count}");
        return true;
    }

    public void Present(Texture2D texture, double fadeSeconds)
    {
        if (!_initialized || texture is null) return;
        var id = texture.ResourcePath.GetFile().GetBaseName();
        if (!_weights.ContainsKey(id)) { GD.PushWarning($"zero-3d: unknown pose {id}"); return; }
        _start = new Dictionary<string, float>(_weights, StringComparer.Ordinal);
        _target = id;
        _duration = double.IsFinite(fadeSeconds) ? Math.Clamp(fadeSeconds, 0, 1) : 0;
        _elapsed = 0;
        if (_duration <= 0) Apply(1f);
    }

    public override void _Process(double delta)
    {
        if (!IsBusy) return;
        _elapsed = Math.Min(_duration, _elapsed + Math.Max(0, delta));
        var t = (float)(_elapsed / _duration);
        Apply(t * t * (3f - 2f * t));
    }

    private void Apply(float amount)
    {
        foreach (var id in new List<string>(_weights.Keys))
        {
            var end = id == _target && id != "neutral_1" ? 1f : 0f;
            _weights[id] = Mathf.Lerp(_start.GetValueOrDefault(id), end, amount);
            for (var i = 0; i < _meshes.Count; i++)
                if (_indices[i].TryGetValue(id, out var index)) _meshes[i].SetBlendShapeValue(index, _weights[id]);
        }
    }

    private static void CollectMeshes(Node node, List<MeshInstance3D> result)
    {
        if (node is MeshInstance3D mesh) result.Add(mesh);
        foreach (var child in node.GetChildren()) CollectMeshes(child, result);
    }
}
