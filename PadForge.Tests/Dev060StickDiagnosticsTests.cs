using System;
using System.Collections.Generic;
using PadForge.Common.Input;
using PadForge.Engine;
using PadForge.Services;
using Xunit;

namespace PadForge.Tests
{
    public sealed class Dev060StickDiagnosticsTests
    {
        [Fact]
        public void IdealCircleAndCenteredRest_ProduceCompleteCoverageAndLowError()
        {
            var frames = new List<StickTraceFrame>();
            void Add(long t, short x, short y)
            {
                var point = new TracePoint(x,y);
                var p = TracePad.From(new Gamepad { ThumbLX=x, ThumbLY=y });
                frames.Add(new(t, point, default, p, p));
            }
            for (int i=0; i<=3000; i+=10) Add(i,0,0);
            for (int i=0; i<720; i++)
            {
                double a=(i+.5)*2*Math.PI/720-Math.PI;
                Add(3001+i*9,(short)Math.Round(Math.Cos(a)*32767),(short)Math.Round(Math.Sin(a)*32767));
            }
            var trace = new StickTraceDocument(1,1000,"synthetic","Stopped early",frames.ToArray());
            string report = StickTraceAnalysis.Describe(trace,false);
            Assert.Contains("drift magnitude 0.00%",report);
            Assert.Contains("Rim coverage 36/36",report);
            Assert.Contains("Circle-reference mean absolute radial error 0.00%",report);
        }

        [Fact]
        public void PartialRimDoesNotPretendToMeasureCircularity()
        {
            var trace = new StickTraceDocument(1,1000,"synthetic","Stopped early",
                new[] { new StickTraceFrame(0,default,default,default,default),
                    new StickTraceFrame(4000,new TracePoint(32767,0),default,default,default) });
            string report=StickTraceAnalysis.Describe(trace,false);
            Assert.Contains("Circularity estimate withheld",report);
            Assert.Contains("CHECK: capture is incomplete",report);
        }
    }
}
