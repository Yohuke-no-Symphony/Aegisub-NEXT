using System.Text.Json.Serialization;

namespace AegiNext.Core.Projects;

/// <summary>Scalar values for individual animation properties, two-dimensional or three-dimensional vectors, as well as direct linear values for RGBA.</summary>
[JsonConverter(typeof(AnimationValueJsonConverter))]
public readonly record struct AnimationValue
{
    private readonly double scalar;
    private readonly ScenePoint vector;
    private readonly SceneVector3 vector3;
    private readonly SceneColor color;

    private AnimationValue(double scalar, ScenePoint vector, SceneVector3 vector3, SceneColor color, AnimationValueKind kind)
    {
        this.scalar = scalar;
        this.vector = vector;
        this.vector3 = vector3;
        this.color = color;
        Kind = kind;
    }

    public AnimationValueKind Kind { get; }
    public bool IsVector => Kind == AnimationValueKind.VECTOR;
    public bool IsVector3 => Kind == AnimationValueKind.VECTOR3;
    public bool IsColor => Kind == AnimationValueKind.COLOR;
    public int ComponentCount => Kind switch
    {
        AnimationValueKind.SCALAR => 1,
        AnimationValueKind.VECTOR => 2,
        AnimationValueKind.VECTOR3 => 3,
        AnimationValueKind.COLOR => 4,
        _ => throw new InvalidOperationException("Unknown animation value dimensions.")
    };
    public double Scalar => AsScalar();
    public ScenePoint Vector => AsVector();
    public SceneVector3 Vector3 => AsVector3();
    public SceneColor Color => AsColor();

    /// <summary>Create scalar animation values.</summary>
    public static AnimationValue FromScalar(double value) => new(value, default, default, default, AnimationValueKind.SCALAR);

    /// <summary>Create 2D vector animation values.</summary>
    public static AnimationValue FromVector(ScenePoint value) => new(default, value, default, default, AnimationValueKind.VECTOR);

    /// <summary>Create complete three-dimensional vector animation values.</summary>
    public static AnimationValue FromVector3(SceneVector3 value) => new(default, default, value, default, AnimationValueKind.VECTOR3);

    /// <summary>Create complete pass-through linear RGBA animation values.</summary>
    public static AnimationValue FromColor(SceneColor value) => new(default, default, default, value, AnimationValueKind.COLOR);

    /// <summary>Reading the scalar value failed. It was determined that there was an error in reading the incorrect dimension.</summary>
    public double AsScalar() => Kind == AnimationValueKind.SCALAR ? scalar : throw new InvalidOperationException("The animation value is not a scalar.");

    /// <summary>Failed to read the two-dimensional vector. It seems that the attempt to read the incorrect dimension failed.</summary>
    public ScenePoint AsVector() => IsVector ? vector : throw new InvalidOperationException("The animation value is not a two-dimensional vector.");

    /// <summary>Failed to read the three-dimensional vector. It was determined that the dimension involved in the read operation was incorrect.</summary>
    public SceneVector3 AsVector3() => IsVector3 ? vector3 : throw new InvalidOperationException("The animation value is not a three-dimensional vector.");

    /// <summary>Read direct linear RGBA; read error occurred at the specified dimension.</summary>
    public SceneColor AsColor() => IsColor ? color : throw new InvalidOperationException("The animation value is not a color.");

    /// <summary>Read a component within the specified dimension range.</summary>
    public double GetComponent(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, ComponentCount);
        return Kind switch
        {
            AnimationValueKind.SCALAR => scalar,
            AnimationValueKind.VECTOR => index == 0 ? vector.X : vector.Y,
            AnimationValueKind.VECTOR3 => index switch { 0 => vector3.X, 1 => vector3.Y, _ => vector3.Z },
            _ => index switch { 0 => color.Red, 1 => color.Green, 2 => color.Blue, _ => color.Alpha }
        };
    }

    /// <summary>Replace one component, while retaining the remaining components and their complete dimensions.</summary>
    public AnimationValue WithComponent(int index, double value)
    {
        _ = GetComponent(index);
        return Kind switch
        {
            AnimationValueKind.SCALAR => FromScalar(value),
            AnimationValueKind.VECTOR => FromVector(index == 0 ? vector with { X = value } : vector with { Y = value }),
            AnimationValueKind.VECTOR3 => FromVector3(index switch
            {
                0 => vector3 with { X = value },
                1 => vector3 with { Y = value },
                _ => vector3 with { Z = value }
            }),
            _ => FromColor(index switch
            {
                0 => color with { Red = value },
                1 => color with { Green = value },
                2 => color with { Blue = value },
                _ => color with { Alpha = value }
            })
        };
    }

    /// <summary>Convert a scalar value into a dimensional animation value.</summary>
    public static implicit operator AnimationValue(double value) => FromScalar(value);

    /// <summary>Convert a two-dimensional vector into an animated value with dimensions.</summary>
    public static implicit operator AnimationValue(ScenePoint value) => FromVector(value);

    /// <summary>Convert three-dimensional vectors into animated values with specified dimensions.</summary>
    public static implicit operator AnimationValue(SceneVector3 value) => FromVector3(value);

    /// <summary>Convert the linear RGBA to a dimensional animation value.</summary>
    public static implicit operator AnimationValue(SceneColor value) => FromColor(value);

    /// <summary>Interpolate directly in the same dimension; colors are not pre-multiplied, not encoded as sRGB, and the range of HDR is not cropped.</summary>
    public static AnimationValue Lerp(AnimationValue first, AnimationValue second, double fraction)
    {
        if (first.Kind != second.Kind)
        {
            throw new InvalidOperationException("Animation value dimensions do not match.");
        }

        var result = first;
        for (var index = 0; index < first.ComponentCount; index++)
        {
            var a = first.GetComponent(index);
            result = result.WithComponent(index, a + (second.GetComponent(index) - a) * fraction);
        }

        return result;
    }
}
