using System;
using KeyboardRescue.Core;
using Xunit;

namespace KeyboardRescue.Tests
{
    public class EscalationPolicyTests
    {
        private static readonly DateTime Now = new DateTime(2026, 12, 9, 18, 0, 0);
        private readonly EscalationPolicy _policy = new EscalationPolicy();

        [Fact]
        public void FirstPress_RunsLevel1()
        {
            var d = _policy.Decide(Now, null, 0, null, false);
            Assert.Equal(FixDecision.Run, d.Decision);
            Assert.Equal(1, d.Level);
        }

        [Fact]
        public void PressWithin3Min_NoKey_Escalates()
        {
            var afterL1 = _policy.Decide(Now, Now.AddSeconds(-60), 1, null, false);
            Assert.Equal(FixDecision.Run, afterL1.Decision);
            Assert.Equal(2, afterL1.Level);

            var afterL2 = _policy.Decide(Now, Now.AddSeconds(-60), 2, null, false);
            Assert.Equal(FixDecision.Run, afterL2.Decision);
            Assert.Equal(3, afterL2.Level);
        }

        [Fact]
        public void PressWithin3Min_KeyOnlyBeforeReset_StillEscalates()
        {
            var lastReset = Now.AddSeconds(-60);
            var d = _policy.Decide(Now, lastReset, 1, lastReset.AddSeconds(-30), false);
            Assert.Equal(FixDecision.Run, d.Decision);
            Assert.Equal(2, d.Level);
        }

        [Fact]
        public void AfterLevel3_Exhausted()
        {
            var d = _policy.Decide(Now, Now.AddSeconds(-60), 3, null, false);
            Assert.Equal(FixDecision.Exhausted, d.Decision);
            Assert.Equal(3, d.Level);
        }

        [Fact]
        public void KeyAfterReset_StartsOver()
        {
            var lastReset = Now.AddSeconds(-60);
            var d = _policy.Decide(Now, lastReset, 2, lastReset.AddSeconds(5), false);
            Assert.Equal(FixDecision.Run, d.Decision);
            Assert.Equal(1, d.Level);
        }

        [Fact]
        public void PressAfterWindow_StartsOver()
        {
            var d = _policy.Decide(Now, Now.AddSeconds(-181), 3, null, false);
            Assert.Equal(FixDecision.Run, d.Decision);
            Assert.Equal(1, d.Level);
        }

        [Fact]
        public void InFlight_Ignored()
        {
            var d = _policy.Decide(Now, Now.AddSeconds(-2), 1, null, true);
            Assert.Equal(FixDecision.IgnoreInFlight, d.Decision);
            Assert.Equal(0, d.Level);
        }
    }
}
