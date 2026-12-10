using System;
using System.Collections.Generic;
using System.Linq;
using KeyboardRescue.Core;
using Xunit;

namespace KeyboardRescue.Tests
{
    public class ResetEngineTests
    {
        private const string Id = @"USB\VID_0B05&PID_19B6\5&274D72C6&0&3";
        private static readonly IReadOnlyList<string> Ids = DeviceIds.Default;
        private static readonly DateTime Boot = new DateTime(2026, 11, 20, 16, 28, 10);

        private static DeviceState Ok(DateTime? arrival = null) =>
            new DeviceState { InstanceId = Id, Present = true, StatusOk = true, LastArrival = arrival ?? Boot, Port = 3 };

        private static DeviceState Broken() =>
            new DeviceState { InstanceId = Id, Present = true, StatusOk = false, ProblemCode = 10, LastArrival = Boot, Port = 3 };

        private static DeviceState DisabledState(DateTime? arrival = null) =>
            new DeviceState { InstanceId = Id, Present = true, StatusOk = false, Disabled = true, ProblemCode = 22, LastArrival = arrival ?? Boot, Port = 3 };

        // Evaluates the predicate a few times without sleeping.
        private static bool Instant(Func<bool> condition, TimeSpan timeout)
        {
            for (int i = 0; i < 5; i++) if (condition()) return true;
            return false;
        }

        private static ResetEngine Engine(FakePnp pnp, FakeRunner runner) => new ResetEngine(pnp, runner, Instant);

        [Fact]
        public void Level1_RestartsParent_SuccessWhenStatusOk()
        {
            var pnp = new FakePnp(Id, Ok());
            var runner = new FakeRunner();

            var r = Engine(pnp, runner).Reset(1, Ids);

            Assert.True(r.Found);
            Assert.True(r.Success);
            Assert.Equal(1, r.Level);
            Assert.Equal(new[] { "/restart-device \"" + Id + "\"" }, runner.Args);
            Assert.EndsWith("pnputil.exe", runner.Exes.Single(), StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void Level1_CyclesPort_NoPnputil()
        {
            var runner = new FakeRunner();
            var cycler = new FakeCycler { Works = true };
            var pnp = new FakePnp(Id, Ok(Boot), Ok(Boot.AddDays(19))); // reconnects with a new arrival time
            var r = new ResetEngine(pnp, runner, Instant, cycler).Reset(1, Ids);

            Assert.True(r.Success);
            Assert.Equal(new[] { Id }, cycler.Cycled);
            Assert.Empty(runner.Args);
            Assert.Contains("cycle-port ok", r.Steps);
        }

        [Fact]
        public void Level1_CycleAcceptedButIgnored_FallsBackToRestart()
        {
            var runner = new FakeRunner();
            var r = new ResetEngine(new FakePnp(Id, Ok(Boot)), runner, Instant, new FakeCycler { Works = true }).Reset(1, Ids);

            Assert.Equal(new[] { "/restart-device \"" + Id + "\"" }, runner.Args);
            Assert.Contains(r.Steps, x => x.StartsWith("cycle-port ignored"));
        }

        [Fact]
        public void Level1_CycleFails_FallsBackToRestart()
        {
            var runner = new FakeRunner();
            var r = new ResetEngine(new FakePnp(Id, Ok()), runner, Instant, new FakeCycler { Works = false }).Reset(1, Ids);

            Assert.True(r.Success);
            Assert.Equal(new[] { "/restart-device \"" + Id + "\"" }, runner.Args);
        }

        [Fact]
        public void Vetoed_ReportsBlockingApp()
        {
            var runner = new FakeRunner { ExitFor = a => a.StartsWith("/restart-device") ? 3010 : 0 };
            string askedFor = null;
            var r = new ResetEngine(new FakePnp(Id, Ok()), runner, Instant, null,
                (since, id) => { askedFor = id; return "GHelper.exe"; }).Reset(2, Ids);

            Assert.Equal("GHelper.exe", r.BlockedBy);
            Assert.Equal(Id, askedFor);
            Assert.False(r.Success);
            Assert.Equal("GHelper.exe", r.ToRecord()["blockedBy"]);
        }

        [Fact]
        public void NotVetoed_NoBlockerLookup()
        {
            bool asked = false;
            var r = new ResetEngine(new FakePnp(Id, Ok()), new FakeRunner(), Instant, null,
                (since, id) => { asked = true; return "x"; }).Reset(2, Ids);

            Assert.False(asked);
            Assert.Null(r.BlockedBy);
        }

        [Fact]
        public void Level2_RestartsDevice()
        {
            var runner = new FakeRunner();
            var r = new ResetEngine(new FakePnp(Id, Ok()), runner, Instant, new FakeCycler { Works = true }).Reset(2, Ids);

            Assert.True(r.Success);
            Assert.Equal(new[] { "/restart-device \"" + Id + "\"" }, runner.Args);
        }

        [Fact]
        public void Level3_CyclesHubPortFoundByIds_ThenScans()
        {
            var runner = new FakeRunner();
            var cycler = new FakeCycler { Works = true };
            var pnp = new FakePnp(Id, Ok(Boot), Ok(Boot.AddDays(19)));
            var r = new ResetEngine(pnp, runner, Instant, cycler).Reset(3, Ids);

            Assert.True(r.Success);
            Assert.Equal(Ids, cycler.CycledByIds);
            Assert.Equal(new[] { "/scan-devices" }, runner.Args);
            Assert.True(r.ReEnumerated);
        }

        [Fact]
        public void Level3_CycleFindsNothing_NotSuccess()
        {
            var r = new ResetEngine(new FakePnp(Id, Ok()), new FakeRunner(), Instant, new FakeCycler { Works = false }).Reset(3, Ids);

            Assert.False(r.Success);
            Assert.Contains(r.Steps, x => x.StartsWith("cycle-port-by-id none"));
        }

        [Fact]
        public void AnyLevel_DeviceComesBackDisabled_IsReEnabled()
        {
            var runner = new FakeRunner();
            // before: OK; after the port cycle the device re-arrives disabled (stale disable flag); enable fixes it
            var back = Boot.AddDays(19);
            var pnp = new FakePnp(Id, Ok(Boot), DisabledState(back), DisabledState(back), Ok(back));
            var r = new ResetEngine(pnp, runner, Instant, new FakeCycler { Works = true }).Reset(3, Ids);

            Assert.Contains("/enable-device \"" + Id + "\"", runner.Args);
            Assert.True(r.Success);
        }

        [Fact]
        public void DeviceTurnsDisabledLate_IsReEnabledByFinish()
        {
            var runner = new FakeRunner();
            var D = DisabledState();
            var pnp = new FakePnp(Id, Ok(), Ok(), D, D, D, D, D, D, Ok());
            var r = Engine(pnp, runner).Reset(2, Ids);

            Assert.Contains("/enable-device \"" + Id + "\"", runner.Args);
            Assert.True(r.Success);
        }

        [Fact]
        public void PostResetEnableFails3Times_NotSuccess()
        {
            var runner = new FakeRunner { ExitFor = a => a.StartsWith("/enable-device") ? 1 : 0 };
            var back = Boot.AddDays(19);
            var pnp = new FakePnp(Id, Ok(Boot), DisabledState(back));
            var r = new ResetEngine(pnp, runner, Instant, new FakeCycler { Works = true }).Reset(1, Ids);

            Assert.True(runner.Args.Count(a => a.StartsWith("/enable-device")) >= 3);
            Assert.False(r.Success);
        }

        [Fact]
        public void Ensure_ParentShowsUpOnRecheck_DoesNotCyclePort()
        {
            var pnp = new FakePnp(null, Ok()) { FindSequence = new Queue<string>(new[] { null, Id }) };
            var cycler = new FakeCycler { Works = true };
            var runner = new FakeRunner();
            var r = new ResetEngine(pnp, runner, Instant, cycler).Ensure(Ids);

            Assert.Null(cycler.CycledByIds);
            Assert.Empty(runner.Args);
            Assert.True(r.Found);
        }

        [Fact]
        public void NoLevel_EverRemovesTheDevice()
        {
            for (int level = 1; level <= 3; level++)
            {
                var runner = new FakeRunner { ExitFor = a => 3010 };
                Engine(new FakePnp(Id, Ok()), runner).Reset(level, Ids);
                Assert.DoesNotContain(runner.Args, a => a.StartsWith("/remove-device"));
            }
        }

        [Fact]
        public void Exit3010_SetsNeedsReboot_NotSuccess()
        {
            var runner = new FakeRunner { ExitFor = a => 3010 };
            var r = Engine(new FakePnp(Id, Ok()), runner).Reset(1, Ids);

            Assert.True(r.NeedsReboot);
            Assert.False(r.Success);
        }

        [Fact]
        public void NotFound_NoCommandsRun()
        {
            var runner = new FakeRunner();
            var r = Engine(new FakePnp(null), runner).Reset(1, Ids);

            Assert.False(r.Found);
            Assert.False(r.Success);
            Assert.Empty(runner.Args);
        }

        [Fact]
        public void StatusNeverOk_TimesOut_NotSuccess()
        {
            var r = Engine(new FakePnp(Id, Broken()), new FakeRunner()).Reset(1, Ids);

            Assert.True(r.Found);
            Assert.False(r.Success);
        }

        [Fact]
        public void ReEnumerated_TrueWhenLastArrivalChanges()
        {
            var pnp = new FakePnp(Id, Ok(Boot), Ok(Boot.AddDays(19)));
            var r = Engine(pnp, new FakeRunner()).Reset(1, Ids);

            Assert.True(r.ReEnumerated);
        }

        [Fact]
        public void ReEnumerated_FalseWhenLastArrivalSame()
        {
            var r = Engine(new FakePnp(Id, Ok(Boot)), new FakeRunner()).Reset(1, Ids);
            Assert.False(r.ReEnumerated);
        }

        [Fact]
        public void Ensure_Disabled_Enables()
        {
            var runner = new FakeRunner();
            var r = Engine(new FakePnp(Id, DisabledState(), Ok()), runner).Ensure(Ids);

            Assert.Equal(new[] { "/enable-device \"" + Id + "\"" }, runner.Args);
            Assert.True(r.Success);
        }

        [Fact]
        public void Ensure_Missing_Scans()
        {
            var pnp = new FakePnp(null) { FoundAfterScan = Id };
            var runner = new FakeRunner { ExitFor = a => { if (a == "/scan-devices") pnp.Scanned = true; return 0; } };
            var r = Engine(pnp, runner).Ensure(Ids);

            Assert.Equal(new[] { "/scan-devices" }, runner.Args);
            Assert.True(r.Found);
        }

        [Fact]
        public void Ensure_Missing_CyclesPortByVidPid_ThenScans()
        {
            var pnp = new FakePnp(null) { FoundAfterScan = Id };
            var runner = new FakeRunner { ExitFor = a => { if (a == "/scan-devices") pnp.Scanned = true; return 0; } };
            var cycler = new FakeCycler { Works = true };

            var r = new ResetEngine(pnp, runner, Instant, cycler).Ensure(Ids);

            Assert.Equal(Ids, cycler.CycledByIds);
            Assert.Contains(r.Steps, x => x.StartsWith("cycle-port-by-id ok"));
            Assert.Equal(new[] { "/scan-devices" }, runner.Args);
            Assert.True(r.Found);
        }

        [Fact]
        public void Ensure_Missing_NoCyclerMatch_StillScans()
        {
            var pnp = new FakePnp(null);
            var runner = new FakeRunner();
            var r = new ResetEngine(pnp, runner, Instant, new FakeCycler { Works = false }).Ensure(Ids);

            Assert.Equal(new[] { "/scan-devices" }, runner.Args);
            Assert.False(r.Found);
        }

        [Fact]
        public void Ensure_Ok_NoOp()
        {
            var runner = new FakeRunner();
            var r = Engine(new FakePnp(Id, Ok()), runner).Ensure(Ids);

            Assert.Empty(runner.Args);
            Assert.True(r.Success);
        }

        [Fact]
        public void ToRecord_HasCamelCaseKeys_AndNoInstanceSuffix()
        {
            var r = Engine(new FakePnp(Id, Ok()), new FakeRunner()).Reset(1, Ids);
            var rec = r.ToRecord();

            foreach (var key in new[] { "level", "found", "success", "needsReboot", "reEnumerated", "steps", "before", "after", "elapsedMs" })
                Assert.True(rec.ContainsKey(key), key);
            var before = (IDictionary<string, object>)rec["before"];
            Assert.Equal(@"USB\VID_0B05&PID_19B6", before["id"]);
            Assert.Equal(3, before["port"]);
            Assert.DoesNotContain("274D72C6", new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(rec));
        }

        internal sealed class FakePnp : IPnp
        {
            private string _found;
            private readonly Queue<DeviceState> _states;
            private DeviceState _last;
            public string FoundAfterScan { get; set; }
            public bool Scanned { get; set; }

            public FakePnp(string found, params DeviceState[] states)
            {
                _found = found;
                _states = new Queue<DeviceState>(states);
                _last = states.LastOrDefault() ?? Ok();
            }

            public Queue<string> FindSequence { get; set; }

            public string FindParent(IReadOnlyList<string> hardwareIds)
            {
                if (FindSequence != null && FindSequence.Count > 0)
                {
                    _found = FindSequence.Dequeue();
                    return _found;
                }
                return Scanned && FoundAfterScan != null ? FoundAfterScan : _found;
            }

            public DeviceState GetState(string instanceId)
            {
                if (_states.Count > 0) _last = _states.Dequeue();
                return _last;
            }
        }

        internal sealed class FakeCycler : IPortCycler
        {
            public bool Works { get; set; }
            public List<string> Cycled { get; } = new List<string>();

            public IReadOnlyList<string> CycledByIds { get; private set; }

            public bool Cycle(string instanceId, out string detail)
            {
                Cycled.Add(instanceId);
                detail = Works ? "port 3" : "error 1";
                return Works;
            }

            public bool CycleByIds(IReadOnlyList<string> ids, out string detail)
            {
                CycledByIds = ids;
                detail = Works ? "hub port 3" : "no match";
                return Works;
            }
        }

        internal sealed class FakeRunner : ICommandRunner
        {
            public List<string> Exes { get; } = new List<string>();
            public List<string> Args { get; } = new List<string>();
            public Func<string, int> ExitFor { get; set; } = a => 0;
            public Func<string, bool> ThrowFor { get; set; } = a => false;

            public int Run(string exe, string args, out string output)
            {
                Exes.Add(exe);
                Args.Add(args);
                output = "";
                if (ThrowFor(args)) throw new InvalidOperationException("boom: " + args);
                return ExitFor(args);
            }
        }
    }
}
