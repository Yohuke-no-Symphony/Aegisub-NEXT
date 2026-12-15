using System.Text.Json.Serialization;

namespace AegiNext.Core.Projects;

/// <summary>Translate the local axis to the origin, then scale, rotate, and position it; the parent group transformation is applied to the outer layer.</summary>
public sealed record LayerTransform
{
    /// <summary>Create the default transform.</summary>
    [JsonConstructor]
    public LayerTransform()
    {
    }

    /// <summary>Call the vector transform from the existing component; persistence only saves the vectors.</summary>
    public LayerTransform(double X = 0, double Y = 0, double ScaleX = 1, double ScaleY = 1,
        double Rotation = 0, double AnchorX = 0, double AnchorY = 0)
    {
        Position = new(X, Y);
        Scale = new(ScaleX, ScaleY);
        Pivot = new(AnchorX, AnchorY);
        this.Rotation = Rotation;
    }

    public ScenePoint Position { get; init; }
    public ScenePoint Scale { get; init; } = new(1, 1);
    public ScenePoint Pivot { get; init; }
    public double Rotation { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double RotationX { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double RotationY { get; init; }
    public double PerspectiveDistance { get; init; } = SceneProjection.DEFAULT_DISTANCE;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public SceneVector3 ProjectionTranslation { get; init; }

    [JsonIgnore]
    public double X
    {
        get => Position.X;
        init => Position = Position with { X = value };
    }

    [JsonIgnore]
    public double Y
    {
        get => Position.Y;
        init => Position = Position with { Y = value };
    }

    [JsonIgnore]
    public double ScaleX
    {
        get => Scale.X;
        init => Scale = Scale with { X = value };
    }

    [JsonIgnore]
    public double ScaleY
    {
        get => Scale.Y;
        init => Scale = Scale with { Y = value };
    }

    [JsonIgnore]
    public double AnchorX
    {
        get => Pivot.X;
        init => Pivot = Pivot with { X = value };
    }

    [JsonIgnore]
    public double AnchorY
    {
        get => Pivot.Y;
        init => Pivot = Pivot with { Y = value };
    }
}
