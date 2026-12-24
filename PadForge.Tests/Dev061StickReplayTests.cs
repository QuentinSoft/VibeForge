using System;
using System.IO;
using PadForge.Common.Input;
using PadForge.Engine;
using PadForge.Engine.Data;
using PadForge.Services;
using Xunit;

namespace PadForge.Tests
{
    public sealed class Dev061StickReplayTests
    {
        private static StickTraceDocument Trace()
        {
            var frames = new StickTraceFrame[2500];
            for (int i=0;i<frames.Length;i++)
            {
                short x=(short)(i%50<25 ? 15000 : -15000);
                var p=TracePad.From(new Gamepad { ThumbLX=x, ThumbLY=1000, Buttons=Gamepad.A, LeftTrigger=40000 });
                frames[i]=new(i,new TracePoint(x,1000),default,p,p);
            }
            return new(1,1000,"synthetic","Completed",frames);
        }

        [Fact]
        public void SameTraceAndConfiguration_ReplayDeterministicallyWithFreshHistory()
        {
            var trace=Trace();
            var ps=new PadSetting { LeftThumbSmoothingMs="5", LeftThumbDeadZoneX="12", LeftThumbDeadZoneY="12" };
            var first=StickTraceAnalysis.Replay(trace,ps,false);
            var second=StickTraceAnalysis.Replay(trace,ps.CloneDeep(),false);
            Assert.Equal(first,second);
            Assert.Equal(trace.Frames.Length,first.Length);
            Assert.NotEqual(trace.Frames[20].Mapped.Stick(false),first[20]);
        }

        [Fact]
        public void JsonRoundTripPreservesTimestampsAndAllMappedInputs()
        {
            string file=Path.GetTempFileName();
            try
            {
                var trace=Trace();
                trace.Save(file);
                var result=StickTraceDocument.Load(file);
                Assert.Equal(trace.Frequency,result.Frequency);
                Assert.Equal(trace.Frames,result.Frames);
            }
            finally { File.Delete(file); }
        }

        [Fact]
        public void InvalidTimeOrderIsRejectedBeforeReplay()
        {
            var trace=Trace();
            trace.Frames[5]=trace.Frames[5] with { Ticks=1 };
            Assert.Throws<InvalidDataException>(()=>trace.Validate());
        }
    }
}
