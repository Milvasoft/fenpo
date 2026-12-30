using System.Numerics;
using System.Text.Json;

namespace Fenpo.Core.Motion;

/// <summary>
/// The logo animation: a Lottie file made only of filled shape layers whose outline and rotation move. It reads exactly
/// what that file uses, so Fenpo needs no Lottie package; anything else in a file is refused instead of drawn wrong.
/// </summary>
public sealed class ShapeAnimation
{
    private ShapeAnimation(float width, float height, double frameRate, double frameCount, IReadOnlyList<ShapeLayer> layers)
    {
        Width = width;
        Height = height;
        FrameRate = frameRate;
        FrameCount = frameCount;
        Layers = layers;
    }

    /// <summary>Gets the width of the drawing area.</summary>
    public float Width { get; }

    /// <summary>Gets the height of the drawing area.</summary>
    public float Height { get; }

    /// <summary>Gets the frames per second.</summary>
    public double FrameRate { get; }

    /// <summary>Gets the number of frames; the last one is the finished logo.</summary>
    public double FrameCount { get; }

    /// <summary>Gets the last frame, the finished logo.</summary>
    public double LastFrame => FrameCount - 1;

    /// <summary>Gets the layers from back to front.</summary>
    public IReadOnlyList<ShapeLayer> Layers { get; }

    /// <summary>
    /// Reads an animation.
    /// </summary>
    /// <param name="json">Lottie JSON.</param>
    /// <returns>The animation.</returns>
    /// <exception cref="FormatException">The file uses something this reader does not draw.</exception>
    public static ShapeAnimation Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        // Lottie lists the front layer first.
        var layers = root.GetProperty("layers").EnumerateArray().Select(ShapeLayer.Parse).Reverse().ToList();
        return new ShapeAnimation(root.GetProperty("w").GetSingle(), root.GetProperty("h").GetSingle(), root.GetProperty("fr").GetDouble(), root.GetProperty("op").GetDouble() - root.GetProperty("ip").GetDouble(), layers);
    }
}

/// <summary>
/// One closed, filled outline of a <see cref="ShapeAnimation"/>.
/// </summary>
public sealed class ShapeLayer
{
    private readonly KeyframeTrack _outline;
    private readonly KeyframeTrack _rotation;

    private ShapeLayer(double firstFrame, uint color, Vector2 center, KeyframeTrack outline, KeyframeTrack rotation)
    {
        FirstFrame = firstFrame;
        Color = color;
        Center = center;
        _outline = outline;
        _rotation = rotation;
    }

    /// <summary>Gets the frame the layer appears in.</summary>
    public double FirstFrame { get; }

    /// <summary>Gets the fill colour as 0xRRGGBB. Brand colours, the same in both themes.</summary>
    public uint Color { get; }

    /// <summary>Gets the point the layer turns around.</summary>
    public Vector2 Center { get; }

    /// <summary>Gets the number of corners; the outline has one cubic curve per corner.</summary>
    public int VertexCount => _outline.Size / 6;

    /// <summary>
    /// Gets the rotation in degrees, clockwise.
    /// </summary>
    /// <param name="frame">Frame number, may be between two frames.</param>
    /// <returns>Degrees.</returns>
    public double RotationAt(double frame)
    {
        Span<double> value = stackalloc double[1];
        _rotation.Read(frame, value);
        return value[0];
    }

    /// <summary>
    /// Writes the outline as cubic curves: the start point, then two control points and an end point per corner.
    /// </summary>
    /// <param name="frame">Frame number, may be between two frames.</param>
    /// <param name="points">Receives 1 + 3 × <see cref="VertexCount"/> points.</param>
    public void OutlineAt(double frame, Span<Vector2> points)
    {
        // Per corner: vertex, incoming tangent, outgoing tangent (both relative to the vertex).
        Span<double> values = stackalloc double[_outline.Size];
        _outline.Read(frame, values);
        points[0] = Point(values, 0, 0);

        for (var corner = 0; corner < VertexCount; corner++)
        {
            var next = (corner + 1) % VertexCount;
            points[(corner * 3) + 1] = Point(values, corner, 0) + Point(values, corner, 4);
            points[(corner * 3) + 2] = Point(values, next, 0) + Point(values, next, 2);
            points[(corner * 3) + 3] = Point(values, next, 0);
        }
    }

    internal static ShapeLayer Parse(JsonElement layer)
    {
        var transform = layer.GetProperty("ks");
        var groups = layer.GetProperty("shapes");

        if (layer.GetProperty("ty").GetInt32() != 4 || layer.TryGetProperty("parent", out _) || layer.TryGetProperty("masksProperties", out _) || groups.GetArrayLength() != 1)
        {
            throw new FormatException("Only plain shape layers with one group are supported.");
        }

        JsonElement? outline = null;
        uint? color = null;

        foreach (var item in groups[0].GetProperty("it").EnumerateArray())
        {
            switch (item.GetProperty("ty").GetString())
            {
                case "sh" when outline is null:
                    outline = item.GetProperty("ks");
                    break;
                case "fl" when color is null:
                    color = ReadColor(item.GetProperty("c").GetProperty("k"));
                    break;
                case "tr":
                    break;
                default:
                    throw new FormatException($"Unsupported shape item {item.GetProperty("ty").GetString()}.");
            }
        }

        var center = transform.GetProperty("p").GetProperty("k");
        return new ShapeLayer(
            layer.GetProperty("ip").GetDouble(),
            color ?? throw new FormatException("The layer has no fill."),
            new Vector2(center[0].GetSingle(), center[1].GetSingle()),
            KeyframeTrack.Parse(outline ?? throw new FormatException("The layer has no outline."), ReadOutline),
            KeyframeTrack.Parse(transform.GetProperty("r"), value => value.ValueKind == JsonValueKind.Array ? [value[0].GetDouble()] : [value.GetDouble()]));
    }

    private static Vector2 Point(ReadOnlySpan<double> values, int corner, int offset) => new((float)values[(corner * 6) + offset], (float)values[(corner * 6) + offset + 1]);

    private static uint ReadColor(JsonElement color)
    {
        static uint Channel(JsonElement value) => (uint)Math.Round(value.GetDouble() * 255);
        return (Channel(color[0]) << 16) | (Channel(color[1]) << 8) | Channel(color[2]);
    }

    private static double[] ReadOutline(JsonElement value)
    {
        // A keyframe wraps its outline in an array.
        var shape = value.ValueKind == JsonValueKind.Array ? value[0] : value;
        var vertices = shape.GetProperty("v");
        var incoming = shape.GetProperty("i");
        var outgoing = shape.GetProperty("o");
        var values = new List<double>();

        for (var corner = 0; corner < vertices.GetArrayLength(); corner++)
        {
            foreach (var point in new[] { vertices[corner], incoming[corner], outgoing[corner] })
            {
                values.Add(point[0].GetDouble());
                values.Add(point[1].GetDouble());
            }
        }

        return [.. values];
    }
}
