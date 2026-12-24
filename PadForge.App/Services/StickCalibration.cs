using System;
using System.Globalization;
using System.Linq;
using PadForge.Common.Input;
using PadForge.Engine;
using PadForge.Engine.Data;

namespace PadForge.Services
{
    internal sealed record StickCalibration(string OffsetX, string OffsetY, string RangeX, string RangeY,
        string RangeXNeg, string RangeYNeg, string Directional)
    {
        private static string F(double value) => value.ToString("0.00", CultureInfo.InvariantCulture);
        internal static StickCalibration Read(PadSetting p, bool right) => right
            ? new(p.RightThumbCenterOffsetX, p.RightThumbCenterOffsetY, p.RightThumbMaxRangeX, p.RightThumbMaxRangeY,
                p.RightThumbMaxRangeXNeg, p.RightThumbMaxRangeYNeg, p.RightThumbDirectionalDeadzone)
            : new(p.LeftThumbCenterOffsetX, p.LeftThumbCenterOffsetY, p.LeftThumbMaxRangeX, p.LeftThumbMaxRangeY,
                p.LeftThumbMaxRangeXNeg, p.LeftThumbMaxRangeYNeg, p.LeftThumbDirectionalDeadzone);

        internal void Write(PadSetting p, bool right)
        {
            if (right)
            {
                p.RightThumbCenterOffsetX = OffsetX; p.RightThumbCenterOffsetY = OffsetY;
                p.RightThumbMaxRangeX = RangeX; p.RightThumbMaxRangeY = RangeY;
                p.RightThumbMaxRangeXNeg = RangeXNeg; p.RightThumbMaxRangeYNeg = RangeYNeg;
                p.RightThumbDirectionalDeadzone = Directional;
            }
            else
            {
                p.LeftThumbCenterOffsetX = OffsetX; p.LeftThumbCenterOffsetY = OffsetY;
                p.LeftThumbMaxRangeX = RangeX; p.LeftThumbMaxRangeY = RangeY;
                p.LeftThumbMaxRangeXNeg = RangeXNeg; p.LeftThumbMaxRangeYNeg = RangeYNeg;
                p.LeftThumbDirectionalDeadzone = Directional;
            }
        }

        internal string Describe()
        {
            var d = DirectionalDeadzoneOptions.Parse(Directional);
            return $"Center correction X {OffsetX}%, Y {OffsetY}%\n" +
                $"Range L {RangeXNeg}%, R {RangeX}%, U {RangeY}%, D {RangeYNeg}%\n" +
                (d.Enabled ? $"Inner widths L {d.Left:F2}%, R {d.Right:F2}%, U {d.Up:F2}%, D {d.Down:F2}%" : "Shared inner widths unchanged");
        }

        internal static StickCalibration Recommend(StickTraceDocument doc, PadSetting profile, bool right)
        {
            doc.Validate();
            if (doc.Purpose != "Calibration" || doc.Completion != "Completed" || doc.Frames[0].Ticks > doc.Frequency / 2 ||
                doc.Frames[^1].Ticks < doc.Frequency * 19.5)
                throw new InvalidOperationException("Incomplete calibration. Repeat all phases.");
            for (int i = 1; i < doc.Frames.Length; i++)
                if (doc.Frames[i].Ticks - doc.Frames[i-1].Ticks > doc.Frequency / 4)
                    throw new InvalidOperationException("The capture contains a large observation gap. Repeat while the device is stable.");

            var shape = InputManager.ParseDeadZoneShape(right ? profile.RightThumbDeadZoneShape : profile.LeftThumbDeadZoneShape);
            if (shape is DeadZoneShape.DiagonalCross or DeadZoneShape.SlopedAxial or DeadZoneShape.SlopedScaledAxial)
                throw new InvalidOperationException("Select radial, axial, square or hybrid inner deadzone for center calibration.");
            if (!string.IsNullOrEmpty(right ? profile.RightThumbBoundaryMap : profile.LeftThumbBoundaryMap) ||
                InnerArmCurve.Parse(right ? profile.RightThumbInnerArmCurve : profile.LeftThumbInnerArmCurve).ActiveFor(shape) != null)
                throw new InvalidOperationException("An existing boundary map or custom arm curve is active. Calibration will not replace it; use a separate preset without it.");
            // Calibrate the actual mapped, pre-tuning signal. Refuse mappings
            // that do not track the corresponding physical stick in this capture.
            foreach (var f in doc.Frames)
            {
                var physical = right ? f.RawRight : f.RawLeft;
                var mapped = f.Mapped.Stick(right);
                if (Math.Abs(physical.Nx - mapped.Nx) > .035 || Math.Abs(physical.Ny - mapped.Ny) > .035)
                    throw new InvalidOperationException("Physical and mapped stick positions differ. Use a standard direct stick mapping for calibration.");
            }
            TracePoint[] Phase(double start, double end) => doc.Frames
                .Where(f => f.Ticks >= start * doc.Frequency && f.Ticks < end * doc.Frequency)
                .Select(f => f.Mapped.Stick(right)).ToArray();
            var initial = Phase(.4, 2.8);
            var final = Phase(18.5, 20);
            if (initial.Length < 50 || final.Length < 50)
                throw new InvalidOperationException("Not enough centered samples. Repeat and leave the stick untouched at both rest phases.");
            double cx = initial.Average(p => p.Nx), cy = initial.Average(p => p.Ny);
            if (Math.Abs(cx) > .12 || Math.Abs(cy) > .12 ||
                Math.Abs(final.Average(p => p.Nx) - cx) > .02 || Math.Abs(final.Average(p => p.Ny) - cy) > .02)
                throw new InvalidOperationException("Center is displaced or inconsistent between rest phases.");
            var rest = initial.Concat(final).ToArray();
            if (Math.Sqrt(rest.Average(p => Math.Pow(p.Nx - cx, 2) + Math.Pow(p.Ny - cy, 2))) > .02 ||
                rest.Any(p => Math.Abs(p.Nx - cx) > .07 || Math.Abs(p.Ny - cy) > .07))
                throw new InvalidOperationException("Center samples are noisy or the stick moved during a rest phase.");

            var sectors = new bool[36];
            foreach (var p in Phase(3.2, 10))
            {
                double x = p.Nx - cx, y = p.Ny - cy;
                if (x*x + y*y < .65*.65) continue;
                int sector = (int)Math.Floor((Math.Atan2(y, x) + Math.PI) * 36 / (2 * Math.PI)) % 36;
                sectors[sector] = true;
            }
            if (sectors.Count(v => v) < 30)
                throw new InvalidOperationException("Incomplete rim rotation. Cover the entire outer edge during the circle phase.");

            double Range(double start, Func<TracePoint, double> primary, Func<TracePoint, double> cross)
            {
                var held = Phase(start + .35, start + 1.9)
                    .Where(p => primary(p) > .65 && Math.Abs(cross(p)) < .20)
                    .Select(primary).OrderBy(v => v).ToArray();
                if (held.Length < 50)
                    throw new InvalidOperationException("A cardinal hold was missing or too diagonal. Follow all four direction prompts.");
                return Math.Clamp(held[(held.Length - 1) * 95 / 100] * 100, 65, 100);
            }
            double left = Range(10, p => cx - p.Nx, p => p.Ny - cy);
            double rightRange = Range(12, p => p.Nx - cx, p => p.Ny - cy);
            double up = Range(14, p => p.Ny - cy, p => p.Nx - cx);
            double down = Range(16, p => cy - p.Ny, p => p.Nx - cx);
            double Width(Func<TracePoint, double> delta)
            {
                var values = rest.Select(p => Math.Max(0, delta(p))).OrderBy(v => v).ToArray();
                return Math.Ceiling((values[(values.Length - 1) * 99 / 100] * Math.Sqrt(2) * 100 + .75) * 100) / 100;
            }
            var directional = new DirectionalDeadzoneOptions(true, Width(p => cx - p.Nx), Width(p => p.Nx - cx),
                Width(p => p.Ny - cy), Width(p => cy - p.Ny));
            return new(F(-cx * 100), F(-cy * 100), F(rightRange), F(up), F(left), F(down), directional.ToStorage());
        }
    }
}
