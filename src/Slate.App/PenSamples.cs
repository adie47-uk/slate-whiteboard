using System.Windows;
using System.Windows.Input;

namespace Slate.App;

internal readonly record struct PenSample(Point Position, float Pressure);

internal static class PenSamples
{
    internal static IReadOnlyList<PenSample> Read(Point position, StylusPointCollection packets)
    {
        if (!double.IsFinite(position.X) || !double.IsFinite(position.Y)) return [];
        var pressure = packets.Count > 0 ? packets[^1].PressureFactor : .5f;
        // GetPosition is relative to the surface in device-independent pixels.
        // Keep high-resolution coalesced packets only if their final position
        // agrees with it. Some tablet/driver paths expose a different coordinate
        // space in GetStylusPoints; mixing the two draws a line off the canvas.
        if (packets.Count > 0)
        {
            var last = packets[^1];
            if (double.Hypot(last.X - position.X, last.Y - position.Y) <= 1 &&
                packets.All(p => double.IsFinite(p.X) && double.IsFinite(p.Y)))
                return packets.Select(p => new PenSample(new Point(p.X, p.Y), p.PressureFactor)).ToArray();
        }
        return [new PenSample(position, pressure)];
    }
}
