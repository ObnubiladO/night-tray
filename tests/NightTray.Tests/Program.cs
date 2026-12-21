using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.ExceptionServices;
using System.Text;
using NightTray.Core;
using NightTray.Tests;
using NightTray.UI;
using static NightTray.Tests.Fixtures;

namespace NightTray.Tests;

internal static class Program
{
    private static readonly List<(string Name, Func<Task> Run)> Tests = [];

    private static async Task<int> Main()
    {
        Register();

        int failed = 0;
        foreach (var (name, run) in Tests)
        {
            try
            {
                await run();
                Console.WriteLine($"PASS  {name}");
            }
            catch (Exception ex)
            {
                failed++;
                Console.WriteLine($"FAIL  {name}");
                Console.WriteLine($"      {ex.Message}");
                Console.WriteLine(ex.StackTrace);
            }
        }

        Console.WriteLine();
        Console.WriteLine($"{Tests.Count - failed}/{Tests.Count} tests passed.");
        return failed == 0 ? 0 : 1;
    }

    private static void Register()
    {
        Test("settings fixtures round-trip byte-for-byte", () =>
        {
            var fixtures = new (string Name, string Hex)[]
            {
                ("set hours", SettingsSetHours),
                ("live", SettingsLive),
                ("previewing", SettingsPreviewing),
                ("temperature out of range", SettingsTemperatureOutOfRange),
                ("unknown fields", SettingsWithUnknownFields),
                ("without temperature", SettingsWithoutTemperature),
                ("live values from this PC", LiveSettingsFromThisPc),
            };

            foreach (var (name, hex) in fixtures)
            {
                var record = SettingsRecord.FromBytes(B(hex));
                BytesEqual(B(hex), record.ToBytes(), $"settings {name}");
            }
        });

        Test("settings fields decode as expected", () =>
        {
            var live = SettingsRecord.FromBytes(B(SettingsLive));
            AssertEqual(3426, live.ColorTemperatureKelvin, "live temperature");
            AssertEqual(false, live.IsPreviewing, "live preview");
            AssertEqual(1791093359UL, live.ModifiedUnixSeconds, "live modified");

            var previewing = SettingsRecord.FromBytes(B(SettingsPreviewing));
            AssertEqual(true, previewing.IsPreviewing, "preview flag");
            AssertEqual(2790, previewing.ColorTemperatureKelvin, "preview temperature");

            var outOfRange = SettingsRecord.FromBytes(B(SettingsTemperatureOutOfRange));
            AssertEqual(7000, outOfRange.ColorTemperatureKelvin, "out-of-range temperature preserved");

            var withoutTemperature = SettingsRecord.FromBytes(B(SettingsWithoutTemperature));
            AssertEqual<int?>(null, withoutTemperature.ColorTemperatureKelvin, "absent temperature");

            var thisPc = SettingsRecord.FromBytes(B(LiveSettingsFromThisPc));
            AssertEqual(4168, thisPc.ColorTemperatureKelvin, "this PC temperature");
            AssertEqual(false, thisPc.IsPreviewing, "this PC preview");
        });

        Test("settings keep unknown fields when temperature changes", () =>
        {
            var record = SettingsRecord.FromBytes(B(SettingsWithUnknownFields));
            record.SetColorTemperature(3400);
            BytesEqual(B(SettingsWithUnknownFields3400), record.ToBytes(), "unknown fields with 3400K");
        });

        Test("settings add a missing temperature in the right place", () =>
        {
            var record = SettingsRecord.FromBytes(B(SettingsWithoutTemperature));
            record.SetColorTemperature(3400);
            BytesEqual(B(SettingsWithoutTemperatureSetTo3400), record.ToBytes(), "absent temperature set to 3400K");
        });

        Test("settings preview flag round-trips", () =>
        {
            var record = SettingsRecord.FromBytes(B(SettingsSetHours));
            AssertEqual(false, record.IsPreviewing, "initial preview");
            record.SetPreviewing(true);
            AssertEqual(true, SettingsRecord.FromBytes(record.ToBytes()).IsPreviewing, "preview on");
            record.SetPreviewing(false);
            BytesEqual(B(SettingsSetHours), record.ToBytes(), "preview off again");
        });

        Test("settings reject wrong field types and trailing data", () =>
        {
            Throws<BondFormatException>(() => SettingsRecord.FromBytes(B(SettingsTemperatureAsInt32)), "Int32 temperature");
            Throws<BondFormatException>(
                () => SettingsRecord.FromBytes(B(SettingsModifiedAsInt64)),
                "Int64 envelope timestamp");

            var trailing = B(SettingsSetHours).Concat(new byte[] { 0x00 }).ToArray();
            Throws<BondFormatException>(() => SettingsRecord.FromBytes(trailing), "trailing data");
            Throws<BondFormatException>(() => SettingsRecord.FromBytes([0x43, 0x42, 0x01]), "truncated header");

            var record = SettingsRecord.FromBytes(B(SettingsSetHours));
            Throws<NightLightException>(() => record.SetColorTemperature(1199), "temperature below range");
            Throws<NightLightException>(() => record.SetColorTemperature(6501), "temperature above range");
        });

        Test("state fixtures round-trip byte-for-byte", () =>
        {
            var fixtures = new (string Name, string Hex)[]
            {
                ("inactive", StateInactive),
                ("active", StateActive),
                ("live", StateLive),
                ("unusable", StateUnusable),
                ("explicit usable", StateUsableExplicit),
                ("unknown field", StateWithUnknownField),
                ("unknown field active", StateWithUnknownFieldActive),
                ("active scheduled", StateActiveScheduled),
                ("live values from this PC", LiveStateFromThisPc),
            };

            foreach (var (name, hex) in fixtures)
            {
                var record = StateRecord.FromBytes(B(hex));
                BytesEqual(B(hex), record.ToBytes(), $"state {name}");
            }
        });

        Test("state fields decode as expected", () =>
        {
            var inactive = StateRecord.FromBytes(B(StateInactive));
            AssertEqual(false, inactive.IsActive, "inactive");
            AssertEqual(true, inactive.IsManualTransition, "manual cause");
            AssertEqual(1, inactive.TransitionCause, "manual cause value");

            var active = StateRecord.FromBytes(B(StateActive));
            AssertEqual(true, active.IsActive, "active");

            var scheduled = StateRecord.FromBytes(B(StateActiveScheduled));
            AssertEqual(true, scheduled.IsActive, "scheduled active");
            AssertEqual(false, scheduled.IsManualTransition, "scheduled cause");

            var live = StateRecord.FromBytes(B(LiveStateFromThisPc));
            AssertEqual(false, live.IsActive, "this PC active");
            AssertEqual(true, live.IsManualTransition, "this PC manual");
            AssertEqual(true, live.IsUsable, "this PC usable");

            var unusable = StateRecord.FromBytes(B(StateUnusable));
            AssertEqual(false, unusable.IsUsable, "unusable fixture");

            var explicitUsable = StateRecord.FromBytes(B(StateUsableExplicit));
            AssertEqual(true, explicitUsable.IsUsable, "explicit usable fixture");
        });

        Test("state toggling matches reference bytes", () =>
        {
            var inactive = StateRecord.FromBytes(B(StateInactive));
            inactive.SetActive(true);
            BytesEqual(B(StateActive), inactive.ToBytes(), "inactive to active");

            var active = StateRecord.FromBytes(B(StateActive));
            active.SetActive(false);
            BytesEqual(B(StateInactive), active.ToBytes(), "active to inactive");

            var unknown = StateRecord.FromBytes(B(StateWithUnknownField));
            unknown.SetActive(true);
            BytesEqual(B(StateWithUnknownFieldActive), unknown.ToBytes(), "unknown field preserved on activation");
        });

        Test("state rejects a status of the wrong type", () =>
        {
            Throws<BondFormatException>(() => StateRecord.FromBytes(B(StateStatusAsBool)), "status as bool");
        });

        Test("strength mapping matches the Windows slider", () =>
        {
            AssertEqual(6500, StrengthMapping.KelvinFromStrength(0), "0%");
            AssertEqual(4168, StrengthMapping.KelvinFromStrength(44), "44%");
            AssertEqual(2790, StrengthMapping.KelvinFromStrength(70), "70%");
            AssertEqual(1200, StrengthMapping.KelvinFromStrength(100), "100%");
            AssertEqual(0, StrengthMapping.StrengthFromKelvin(6500), "6500K");
            AssertEqual(44, StrengthMapping.StrengthFromKelvin(4168), "4168K");
            AssertEqual(70, StrengthMapping.StrengthFromKelvin(2790), "2790K");
            AssertEqual(100, StrengthMapping.StrengthFromKelvin(1200), "1200K");
            AssertEqual(0, StrengthMapping.StrengthFromKelvin(7000), "out-of-range hot");
            AssertEqual(100, StrengthMapping.StrengthFromKelvin(1000), "out-of-range cold");
            AssertEqual(6500, StrengthMapping.KelvinFromStrength(-5), "clamped low percent");
            AssertEqual(1200, StrengthMapping.KelvinFromStrength(150), "clamped high percent");

            for (int percent = 0; percent <= 100; percent++)
            {
                int kelvin = StrengthMapping.KelvinFromStrength(percent);
                AssertEqual(percent, StrengthMapping.StrengthFromKelvin(kelvin), $"round trip {percent}%");
                AssertTrue(kelvin is >= 1200 and <= 6500, $"kelvin range for {percent}%");
            }

            AssertEqual("3426 K", StrengthMapping.FormatKelvin(3426), "kelvin label");
            AssertEqual("6500 K", StrengthMapping.FormatKelvin(6500), "neutral kelvin label");
            AssertEqual("1200 K", StrengthMapping.FormatKelvin(1200), "warmest kelvin label");
            AssertEqual("58%", StrengthMapping.FormatPercent(58), "percent label");
        });

        Test("handle turns Night Light on and off, writing only state", () =>
        {
            var (store, handle, clock) = MakeHandle();
            byte[] originalSettings = B(SettingsSetHours);

            AssertTrue(handle.SetActive(true), "first activation writes");
            AssertEqual(1, store.Writes.Count, "one write");
            AssertEqual(NightLightRegistryRecord.State, store.Writes[0].Record, "only state is written");
            AssertTrue(store.Writes.All(w => w.Record == NightLightRegistryRecord.State), "settings untouched");
            BytesEqual(originalSettings, store.Raw(NightLightRegistryRecord.Settings)!, "settings bytes unchanged");

            var state = State(store);
            AssertEqual(true, state.IsActive, "active");
            AssertEqual(1, state.TransitionCause, "manual cause");
            AssertEqual(
                unchecked((ulong)clock.Now().UtcDateTime.ToFileTimeUtc()),
                state.LastTransitionFileTime,
                "last transition FILETIME");
            AssertEqual(1800000000UL, state.ModifiedUnixSeconds, "state timestamp");

            AssertEqual(false, handle.SetActive(true), "already active does not write");
            AssertEqual(1, store.Writes.Count, "still one write");

            clock.Advance(TimeSpan.FromSeconds(5));
            AssertTrue(handle.SetActive(false), "deactivation writes");
            AssertEqual(2, store.Writes.Count, "two writes");
            var off = State(store);
            AssertEqual(false, off.IsActive, "inactive");
            AssertEqual(true, off.IsManualTransition, "manual cause after turning off");
            AssertEqual(1800000005UL, off.ModifiedUnixSeconds, "state timestamp advances");
        });

        Test("handle preview sequence applies live temperature with advancing timestamps", () =>
        {
            var (store, handle, _) = MakeHandle();

            AssertEqual(false, handle.StartPreview(), "preview was off");
            var started = Settings(store);
            AssertEqual(true, started.IsPreviewing, "preview on");
            AssertEqual(2790, started.ColorTemperatureKelvin, "temperature kept when preview starts");
            AssertEqual(1800000000UL, started.ModifiedUnixSeconds, "start timestamp");

            AssertEqual(true, handle.PreviewTemperature(3400), "preview already on");
            var warm = Settings(store);
            AssertEqual(true, warm.IsPreviewing, "still previewing");
            AssertEqual(3400, warm.ColorTemperatureKelvin, "temperature step");
            AssertEqual(1800000002UL, warm.ModifiedUnixSeconds, "step timestamp");

            AssertEqual(true, handle.PreviewTemperature(2400), "next step");
            var warmer = Settings(store);
            AssertEqual(2400, warmer.ColorTemperatureKelvin, "second temperature step");
            AssertEqual(1800000004UL, warmer.ModifiedUnixSeconds, "second step timestamp");

            AssertEqual(true, handle.EndPreview(), "preview was on");
            var ended = Settings(store);
            AssertEqual(false, ended.IsPreviewing, "preview off");
            AssertEqual(2400, ended.ColorTemperatureKelvin, "temperature kept after preview");
            AssertEqual(1800000006UL, ended.ModifiedUnixSeconds, "end timestamp");
            AssertEqual(4, store.Writes.Count, "four settings writes");
            AssertEqual(0, store.Writes.Count(w => w.Record == NightLightRegistryRecord.State), "no state writes");
        });

        Test("handle end-preview-if-needed skips a redundant write", () =>
        {
            var (store, handle, _) = MakeHandle();
            AssertEqual(false, handle.EndPreviewIfNeeded(), "no preview to clear");
            AssertEqual(0, store.Writes.Count, "no write");

            handle.PreviewTemperature(3400);
            int writes = store.Writes.Count;
            AssertEqual(true, handle.EndPreviewIfNeeded(), "preview cleared");
            AssertEqual(writes + 1, store.Writes.Count, "one cleanup write");
            AssertEqual(false, handle.EndPreviewIfNeeded(), "already clear");
            AssertEqual(writes + 1, store.Writes.Count, "cleanup did not repeat");
        });

        Test("handle startup margin only applies without a persisted floor", () =>
        {
            var clock = new FakeClock(DateTimeOffset.UnixEpoch.AddSeconds(1700000000));
            var store = new MemoryStore()
                .With(NightLightRegistryRecord.Settings, B(SettingsSetHours))
                .With(NightLightRegistryRecord.State, B(StateInactive));

            var handle = new NightLightHandle(store, clock.Now, startupMargin: true);
            handle.StartPreview();
            AssertEqual(1742540908UL + 699UL, Settings(store).ModifiedUnixSeconds, "first write has 699s margin");
            handle.EndPreviewIfNeeded();
            AssertEqual(1742540908UL + 701UL, Settings(store).ModifiedUnixSeconds, "later writes step by 2s");

            var floorStore = new MemoryStore()
                .With(NightLightRegistryRecord.Settings, B(SettingsSetHours))
                .With(NightLightRegistryRecord.State, B(StateInactive));
            var floorClock = new FakeClock(DateTimeOffset.UnixEpoch.AddSeconds(1800000000));
            var floored = new NightLightHandle(
                floorStore,
                floorClock.Now,
                startupMargin: true,
                settingsTimestampFloor: 2000000000,
                stateTimestampFloor: 2100000000);

            floored.StartPreview();
            AssertEqual(2000000002UL, Settings(floorStore).ModifiedUnixSeconds, "floor used instead of margin");
            floored.SetActive(true);
            AssertEqual(2100000002UL, State(floorStore).ModifiedUnixSeconds, "state floor used");
        });

        Test("handle remembers its own highest timestamp after another writer lowers the stored one", () =>
        {
            var (store, handle, _) = MakeHandle();
            handle.StartPreview();
            AssertEqual(1800000000UL, Settings(store).ModifiedUnixSeconds, "first write");

            store.ReplaceWithoutLogging(NightLightRegistryRecord.Settings, B(SettingsSetHours));
            handle.PreviewTemperature(3400);
            AssertEqual(1800000002UL, Settings(store).ModifiedUnixSeconds, "write stays above handle history");
        });

        Test("handle reads an effective snapshot", () =>
        {
            var store = new MemoryStore()
                .With(NightLightRegistryRecord.Settings, B(SettingsWithoutTemperature))
                .With(NightLightRegistryRecord.State, B(StateInactive));
            var handle = new NightLightHandle(store);
            var snapshot = handle.ReadSnapshot();
            AssertEqual(true, snapshot.Supported, "supported");
            AssertEqual(false, snapshot.Active, "inactive");
            AssertEqual(6500, snapshot.Kelvin, "absent temperature is neutral");
            AssertEqual(0, snapshot.StrengthPercent, "strength");
            AssertEqual(false, snapshot.Previewing, "preview");
        });

        Test("controller cleans a leftover preview at startup", () =>
        {
            var store = new MemoryStore()
                .With(NightLightRegistryRecord.Settings, B(SettingsPreviewing))
                .With(NightLightRegistryRecord.State, B(StateInactive));
            var handle = new NightLightHandle(store);
            using var controller = new NightLightController(handle);

            AssertEqual(true, controller.IsSupported, "supported");
            AssertEqual(false, controller.CurrentSnapshot.Previewing, "preview cleared");
            AssertEqual(false, controller.CurrentSnapshot.Active, "state left off");
            AssertEqual(false, Settings(store).IsPreviewing, "stored preview cleared");
            AssertEqual(false, State(store).IsActive, "state record untouched");
            AssertEqual(1, store.Writes.Count, "one cleanup write");
        });

        Test("controller reports unsupported Night Light and performs no writes", async () =>
        {
            var store = new MemoryStore();
            var handle = new NightLightHandle(store);
            using var controller = new NightLightController(handle);

            AssertEqual(false, controller.IsSupported, "unsupported");
            AssertEqual(false, controller.CurrentSnapshot.Supported, "snapshot unsupported");
            AssertEqual("Night light isn't available on this PC.", controller.LastError, "message");

            await controller.SetActiveAsync(true);
            await controller.BeginOrContinueAdjustmentAsync(50);
            await controller.ToggleAsync();
            await controller.AdjustByAsync(2);
            await controller.FinishAdjustmentNowAsync();

            AssertEqual(0, store.Writes.Count, "no writes");
            AssertEqual(false, controller.CurrentSnapshot.Supported, "still unsupported");
            AssertEqual("Night light isn't available on this PC.", controller.LastError, "unsupported error retained");
        });

        Test("controller adjustment auto-enables, previews live, then ends", async () =>
        {
            var store = new MemoryStore()
                .With(NightLightRegistryRecord.Settings, B(SettingsLive))
                .With(NightLightRegistryRecord.State, B(StateInactive));
            var clock = new FakeClock(DateTimeOffset.UnixEpoch.AddSeconds(1800000000));
            var handle = new NightLightHandle(store, clock.Now);
            using var controller = new NightLightController(
                handle,
                observeRegistry: false,
                adjustmentDebounce: TimeSpan.FromMilliseconds(180),
                previewHold: TimeSpan.FromMilliseconds(1));

            AssertEqual(false, controller.CurrentSnapshot.Active, "initially off");

            await controller.BeginOrContinueAdjustmentAsync(60);
            var started = controller.CurrentSnapshot;
            AssertEqual(true, started.Active, "auto-enabled");
            AssertEqual(true, started.Previewing, "preview on");
            AssertEqual(3320, started.Kelvin, "60% temperature");

            var activeState = State(store);
            AssertEqual(true, activeState.IsActive, "stored state active");
            AssertEqual(true, activeState.IsManualTransition, "manual transition recorded");
            var previewSettings = Settings(store);
            AssertEqual(true, previewSettings.IsPreviewing, "stored preview on");
            AssertEqual(3320, previewSettings.ColorTemperatureKelvin, "stored step temperature");

            int stateWrites = store.Writes.Count(w => w.Record == NightLightRegistryRecord.State);
            AssertEqual(1, stateWrites, "state enabled once");

            await controller.BeginOrContinueAdjustmentAsync(70);
            AssertEqual(true, controller.CurrentSnapshot.Previewing, "still previewing");
            AssertEqual(2790, controller.CurrentSnapshot.Kelvin, "70% temperature");
            AssertEqual(1, store.Writes.Count(w => w.Record == NightLightRegistryRecord.State), "state not rewritten");

            await controller.FinishAdjustmentNowAsync();
            var finished = controller.CurrentSnapshot;
            AssertEqual(true, finished.Active, "stays on");
            AssertEqual(false, finished.Previewing, "preview ended");
            AssertEqual(2790, finished.Kelvin, "final temperature");
            AssertEqual(false, Settings(store).IsPreviewing, "stored preview ended");
            AssertEqual(true, State(store).IsActive, "state still active");

            await controller.BeginOrContinueAdjustmentAsync(40);
            AssertEqual(true, controller.CurrentSnapshot.Previewing, "preview on for debounce test");
            AssertEqual(4380, controller.CurrentSnapshot.Kelvin, "40% temperature");
            await WaitUntilAsync(() => !controller.CurrentSnapshot.Previewing, 1500, "automatic preview end");
            AssertEqual(true, controller.CurrentSnapshot.Active, "still on after automatic end");
            AssertEqual(4380, controller.CurrentSnapshot.Kelvin, "automatic end keeps temperature");
            AssertEqual(false, Settings(store).IsPreviewing, "stored preview ended automatically");
        });

        Test("controller turning off clears a live preview and cancels the adjustment", async () =>
        {
            var store = new MemoryStore()
                .With(NightLightRegistryRecord.Settings, B(SettingsLive))
                .With(NightLightRegistryRecord.State, B(StateInactive));
            var handle = new NightLightHandle(store, () => DateTimeOffset.UnixEpoch.AddSeconds(1800000000));
            using var controller = new NightLightController(
                handle,
                observeRegistry: false,
                adjustmentDebounce: TimeSpan.FromMilliseconds(80),
                previewHold: TimeSpan.FromMilliseconds(1));

            await controller.BeginOrContinueAdjustmentAsync(55);
            AssertEqual(true, controller.CurrentSnapshot.Active, "on");
            AssertEqual(true, controller.CurrentSnapshot.Previewing, "previewing");

            await controller.SetActiveAsync(false);
            var off = controller.CurrentSnapshot;
            AssertEqual(false, off.Active, "off");
            AssertEqual(false, off.Previewing, "preview cleared");
            AssertEqual(false, State(store).IsActive, "stored state off");
            AssertEqual(false, Settings(store).IsPreviewing, "stored preview cleared");

            // Simulate another writer enabling preview after cancellation, then wait well past the
            // original debounce interval to verify no delayed cleanup clears the external preview.
            int writesAfterOff = store.Writes.Count;
            store.ReplaceWithoutLogging(NightLightRegistryRecord.Settings, B(SettingsPreviewing));

            await Task.Delay(220);
            AssertEqual(writesAfterOff, store.Writes.Count, "cancelled debounce performed no writes");
            AssertEqual(false, controller.CurrentSnapshot.Active, "debounced work did not turn it back on");
            AssertEqual(true, Settings(store).IsPreviewing, "external preview was not cleared by cancelled debounce");
        });

        Test("controller toggle uses stored temperature without a preview", async () =>
        {
            var store = new MemoryStore()
                .With(NightLightRegistryRecord.Settings, B(SettingsLive))
                .With(NightLightRegistryRecord.State, B(StateInactive));
            byte[] originalSettings = B(SettingsLive);
            var handle = new NightLightHandle(store, () => DateTimeOffset.UnixEpoch.AddSeconds(1800000000));
            using var controller = new NightLightController(handle);

            await controller.SetActiveAsync(true);
            AssertEqual(true, controller.CurrentSnapshot.Active, "on");
            AssertEqual(false, controller.CurrentSnapshot.Previewing, "no preview");
            BytesEqual(originalSettings, store.Raw(NightLightRegistryRecord.Settings)!, "settings untouched by turning on");

            await controller.SetActiveAsync(false);
            AssertEqual(false, controller.CurrentSnapshot.Active, "off");
            BytesEqual(originalSettings, store.Raw(NightLightRegistryRecord.Settings)!, "settings untouched by turning off");
        });

        Test("controller publishes its timestamp floors", async () =>
        {
            var store = new MemoryStore()
                .With(NightLightRegistryRecord.Settings, B(SettingsLive))
                .With(NightLightRegistryRecord.State, B(StateInactive));
            var saved = new List<(ulong Settings, ulong State)>();
            var handle = new NightLightHandle(store, () => DateTimeOffset.UnixEpoch.AddSeconds(1800000000));
            using var controller = new NightLightController(
                handle,
                persistFloors: (settings, state) => saved.Add((settings, state)),
                observeRegistry: false,
                adjustmentDebounce: TimeSpan.FromMilliseconds(150));

            await controller.SetActiveAsync(true);
            AssertTrue(saved.Count > 0, "floor save after state write");
            AssertTrue(saved[^1].State > 0, "state floor present");

            await controller.BeginOrContinueAdjustmentAsync(30);
            await controller.FinishAdjustmentNowAsync();
            AssertTrue(saved.Any(x => x.Settings > 0), "settings floor present after preview");
        });

        Test("timestamp floor file persists the highest values", () =>
        {
            string directory = Path.Combine(Path.GetTempPath(), "NightTrayTests-" + Guid.NewGuid().ToString("N"));
            string path = Path.Combine(directory, "timestamps.txt");
            try
            {
                var file = new TimestampFloorFile(path);
                AssertEqual(0UL, file.Settings, "no settings floor initially");
                AssertEqual(0UL, file.State, "no state floor initially");

                file.Save(100, 200);
                var loaded = new TimestampFloorFile(path);
                AssertEqual(100UL, loaded.Settings, "loaded settings");
                AssertEqual(200UL, loaded.State, "loaded state");

                loaded.Save(50, 300);
                var loadedAgain = new TimestampFloorFile(path);
                AssertEqual(100UL, loadedAgain.Settings, "settings floor never decreases");
                AssertEqual(300UL, loadedAgain.State, "state floor advances");
            }
            finally
            {
                try
                {
                    Directory.Delete(directory, recursive: true);
                }
                catch
                {
                    // Best-effort test cleanup.
                }
            }
        });

        Test("controller failed first adjustment retries activation on next step", async () =>
        {
            var store = new MemoryStore()
                .With(NightLightRegistryRecord.Settings, B(SettingsLive))
                .With(NightLightRegistryRecord.State, B(StateInactive));
            var handle = new NightLightHandle(store, () => DateTimeOffset.UnixEpoch.AddSeconds(1800000000));
            using var controller = new NightLightController(
                handle,
                observeRegistry: false,
                adjustmentDebounce: TimeSpan.FromSeconds(5),
                previewHold: TimeSpan.FromMilliseconds(1));

            store.EnqueueWriteFault((rec, _) => rec == NightLightRegistryRecord.State
                ? new NightLightException(NightLightErrorKind.Registry, "Simulated state write failure")
                : null);

            await controller.BeginOrContinueAdjustmentAsync(55);
            AssertEqual(false, controller.CurrentSnapshot.Active, "still off after failed activation");
            AssertEqual(false, controller.CurrentSnapshot.Previewing, "no preview after failed activation");
            AssertTrue(controller.LastError is not null, "error reported");

            await controller.BeginOrContinueAdjustmentAsync(60);
            AssertEqual(true, controller.CurrentSnapshot.Active, "activated on retry step");
            AssertEqual(true, controller.CurrentSnapshot.Previewing, "preview on");
            AssertEqual(60, controller.CurrentSnapshot.StrengthPercent, "60% applied");
            AssertEqual<string?>(null, controller.LastError, "error cleared after recovery");

            await controller.FinishAdjustmentNowAsync();
            AssertEqual(false, controller.CurrentSnapshot.Previewing, "preview cleared");
        });

        Test("controller set-active true during preview clears preview", async () =>
        {
            var store = new MemoryStore()
                .With(NightLightRegistryRecord.Settings, B(SettingsLive))
                .With(NightLightRegistryRecord.State, B(StateInactive));
            var handle = new NightLightHandle(store, () => DateTimeOffset.UnixEpoch.AddSeconds(1800000000));
            using var controller = new NightLightController(
                handle,
                observeRegistry: false,
                adjustmentDebounce: TimeSpan.FromSeconds(5),
                previewHold: TimeSpan.FromMilliseconds(1));

            await controller.BeginOrContinueAdjustmentAsync(65);
            AssertEqual(true, controller.CurrentSnapshot.Previewing, "preview started");

            await controller.SetActiveAsync(true);
            AssertEqual(true, controller.CurrentSnapshot.Active, "stays active");
            AssertEqual(false, controller.CurrentSnapshot.Previewing, "preview cleared by SetActive(true)");
            AssertEqual(false, Settings(store).IsPreviewing, "stored preview cleared");
        });

        Test("controller partial failure on off still clears preview and retries cleanup safely", async () =>
        {
            // Case A: State write fails when turning off, but preview cleanup is still attempted.
            var storeA = new MemoryStore()
                .With(NightLightRegistryRecord.Settings, B(SettingsLive))
                .With(NightLightRegistryRecord.State, B(StateInactive));
            var handleA = new NightLightHandle(storeA, () => DateTimeOffset.UnixEpoch.AddSeconds(1800000000));
            using (var controllerA = new NightLightController(
                       handleA,
                       observeRegistry: false,
                       adjustmentDebounce: TimeSpan.FromSeconds(5),
                       previewHold: TimeSpan.FromMilliseconds(1)))
            {
                await controllerA.BeginOrContinueAdjustmentAsync(60);
                storeA.EnqueueWriteFault((rec, _) => rec == NightLightRegistryRecord.State
                    ? new NightLightException(NightLightErrorKind.Registry, "State write failed")
                    : null);

                await controllerA.SetActiveAsync(false);
                AssertTrue(controllerA.LastError is not null, "state error preserved");
                AssertEqual(true, controllerA.CurrentSnapshot.Active, "reconciled active state");
                AssertEqual(false, controllerA.CurrentSnapshot.Previewing, "preview still cleared despite state error");
                AssertEqual(false, Settings(storeA).IsPreviewing, "stored preview cleared");
            }

            // Case B: State write succeeds, preview cleanup fails once, then bounded retry clears it.
            var storeB = new MemoryStore()
                .With(NightLightRegistryRecord.Settings, B(SettingsLive))
                .With(NightLightRegistryRecord.State, B(StateInactive));
            var handleB = new NightLightHandle(storeB, () => DateTimeOffset.UnixEpoch.AddSeconds(1800000000));
            using (var controllerB = new NightLightController(
                       handleB,
                       observeRegistry: false,
                       adjustmentDebounce: TimeSpan.FromSeconds(5),
                       previewHold: TimeSpan.FromMilliseconds(1),
                       previewRetryDelay: TimeSpan.FromMilliseconds(30)))
            {
                await controllerB.BeginOrContinueAdjustmentAsync(60);
                storeB.EnqueueWriteFault((_, _) => null); // allow State write
                storeB.EnqueueWriteFault((rec, _) => rec == NightLightRegistryRecord.Settings
                    ? new NightLightException(NightLightErrorKind.Registry, "Transient preview clear failure")
                    : null);

                await controllerB.SetActiveAsync(false);
                AssertEqual(false, controllerB.CurrentSnapshot.Active, "partial state write reconciled");
                AssertEqual(true, controllerB.CurrentSnapshot.Previewing, "preview still on right after failure");
                AssertTrue(controllerB.LastError is not null, "preview clear error reported");

                await WaitUntilAsync(() => !controllerB.CurrentSnapshot.Previewing, 1500, "bounded preview cleanup retry");
                AssertEqual(false, Settings(storeB).IsPreviewing, "stored preview cleared by retry");
                AssertEqual<string?>(null, controllerB.LastError, "error cleared once retry succeeded");
            }

            // Case C: A newer adjustment invalidates an older pending cleanup retry.
            var storeC = new MemoryStore()
                .With(NightLightRegistryRecord.Settings, B(SettingsLive))
                .With(NightLightRegistryRecord.State, B(StateInactive));
            var handleC = new NightLightHandle(storeC, () => DateTimeOffset.UnixEpoch.AddSeconds(1800000000));
            using (var controllerC = new NightLightController(
                       handleC,
                       observeRegistry: false,
                       adjustmentDebounce: TimeSpan.FromSeconds(5),
                       previewHold: TimeSpan.FromMilliseconds(1),
                       previewRetryDelay: TimeSpan.FromMilliseconds(80)))
            {
                await controllerC.BeginOrContinueAdjustmentAsync(60);
                storeC.EnqueueWriteFault((rec, _) => rec == NightLightRegistryRecord.Settings
                    ? new NightLightException(NightLightErrorKind.Registry, "Cleanup failed once")
                    : null);
                await controllerC.FinishAdjustmentNowAsync();
                AssertEqual(true, controllerC.CurrentSnapshot.Previewing, "preview left on after failed finish");

                // Start a newer gesture before the retry fires.
                await controllerC.BeginOrContinueAdjustmentAsync(75);
                await Task.Delay(200);
                AssertEqual(true, controllerC.CurrentSnapshot.Previewing, "old retry did not clear newer gesture preview");
                AssertEqual(75, controllerC.CurrentSnapshot.StrengthPercent, "newer strength preserved");
                await controllerC.FinishAdjustmentNowAsync();
            }
        });

        Test("controller unusable state fixture blocks writes", async () =>
        {
            var store = new MemoryStore()
                .With(NightLightRegistryRecord.Settings, B(SettingsLive))
                .With(NightLightRegistryRecord.State, B(StateUnusable));
            var handle = new NightLightHandle(store);

            AssertEqual(false, handle.ReadSnapshot().Supported, "handle reports unusable as unsupported");
            Throws<NightLightException>(() => handle.SetActive(true), "handle refuses write on unusable state");
            AssertEqual(0, store.Writes.Count, "no handle writes");

            using var controller = new NightLightController(handle);
            AssertEqual(false, controller.IsSupported, "controller unsupported");
            AssertEqual(false, controller.CurrentSnapshot.Supported, "snapshot unsupported");
            AssertTrue(controller.LastError is not null, "error present");

            await controller.SetActiveAsync(true);
            await controller.BeginOrContinueAdjustmentAsync(50);
            await controller.ToggleAsync();
            await controller.AdjustByAsync(2);
            AssertEqual(0, store.Writes.Count, "controller performs no writes on unusable state");
            AssertTrue(controller.LastError is not null, "error retained");
        });

        Test("controller recovers automatically after transient startup unavailability", async () =>
        {
            var store = new MemoryStore();
            var handle = new NightLightHandle(store, () => DateTimeOffset.UnixEpoch.AddSeconds(1800000000));
            int watcherStarts = 0;
            using var controller = new NightLightController(
                handle,
                persistFloors: null,
                observeRegistry: true,
                syncContext: null,
                adjustmentDebounce: null,
                previewHold: null,
                healthyPollInterval: TimeSpan.FromSeconds(30),
                fallbackPollInterval: TimeSpan.FromMilliseconds(40),
                recoveryPollInterval: TimeSpan.FromMilliseconds(30),
                previewRetryDelay: null,
                watcherFactory: (_, _) =>
                {
                    Interlocked.Increment(ref watcherStarts);
                    return new FakeWatcher();
                });

            AssertEqual(false, controller.IsSupported, "initially unavailable");
            AssertTrue(controller.LastError is not null, "startup error present");
            AssertEqual(0, watcherStarts, "watcher not started while unavailable");

            // Populate usable state together with a leftover preview to verify recovery cleans it.
            store.With(NightLightRegistryRecord.Settings, B(SettingsPreviewing))
                .With(NightLightRegistryRecord.State, B(StateInactive));

            await WaitUntilAsync(() => controller.IsSupported, 1500, "startup availability recovery");
            AssertEqual(true, controller.CurrentSnapshot.Supported, "snapshot now supported");
            AssertEqual(false, controller.CurrentSnapshot.Previewing, "leftover preview cleared on startup recovery");
            AssertEqual(false, Settings(store).IsPreviewing, "stored leftover preview cleared");
            AssertEqual<string?>(null, controller.LastError, "startup error cleared on recovery");
            AssertEqual(1, watcherStarts, "watcher started once availability returned");

            await controller.SetActiveAsync(true);
            AssertEqual(true, controller.CurrentSnapshot.Active, "writes succeed after recovery");
        });

        Test("controller failed strength write reconciles and notifies even on repeated identical errors", async () =>
        {
            var store = new MemoryStore()
                .With(NightLightRegistryRecord.Settings, B(LiveSettingsFromThisPc))
                .With(NightLightRegistryRecord.State, B(StateActive));
            var handle = new NightLightHandle(store, () => DateTimeOffset.UnixEpoch.AddSeconds(1800000000));
            using var controller = new NightLightController(
                handle,
                observeRegistry: false,
                adjustmentDebounce: TimeSpan.FromSeconds(5),
                previewHold: TimeSpan.FromMilliseconds(1));

            int errorNotifications = 0;
            controller.ErrorChanged += msg =>
            {
                if (msg is not null)
                {
                    Interlocked.Increment(ref errorNotifications);
                }
            };

            store.EnqueueWriteFault((rec, _) => rec == NightLightRegistryRecord.Settings
                ? new NightLightException(NightLightErrorKind.Registry, "Access denied")
                : null);
            await controller.BeginOrContinueAdjustmentAsync(70);

            store.EnqueueWriteFault((rec, _) => rec == NightLightRegistryRecord.Settings
                ? new NightLightException(NightLightErrorKind.Registry, "Access denied")
                : null);
            await controller.BeginOrContinueAdjustmentAsync(80);

            AssertEqual(2, errorNotifications, "ErrorChanged fired for both failed writes");
            AssertEqual(44, controller.CurrentSnapshot.StrengthPercent, "authoritative strength preserved");
        });

        Test("controller rapid unawaited toggles and relative wheel steps execute serially", async () =>
        {
            var store = new MemoryStore()
                .With(NightLightRegistryRecord.Settings, B(LiveSettingsFromThisPc))
                .With(NightLightRegistryRecord.State, B(StateInactive));
            var handle = new NightLightHandle(store, () => DateTimeOffset.UnixEpoch.AddSeconds(1800000000));
            using var controller = new NightLightController(
                handle,
                observeRegistry: false,
                adjustmentDebounce: TimeSpan.FromSeconds(5),
                previewHold: TimeSpan.FromMilliseconds(1));

            var t1 = controller.ToggleAsync();
            var t2 = controller.ToggleAsync();
            var t3 = controller.ToggleAsync();
            await Task.WhenAll(t1, t2, t3);

            AssertEqual(true, controller.CurrentSnapshot.Active, "3 toggles from off end on");
            AssertEqual(3, store.Writes.Count(w => w.Record == NightLightRegistryRecord.State), "3 state writes");

            var w1 = controller.AdjustByAsync(2);
            var w2 = controller.AdjustByAsync(2);
            var w3 = controller.AdjustByAsync(2);
            await Task.WhenAll(w1, w2, w3);

            AssertEqual(50, controller.CurrentSnapshot.StrengthPercent, "44% + 3x2% = 50%");
            await controller.FinishAdjustmentNowAsync();
        });

        Test("controller serialized external refresh clears transient read errors and respects write order", async () =>
        {
            var store = new MemoryStore()
                .With(NightLightRegistryRecord.Settings, B(SettingsLive))
                .With(NightLightRegistryRecord.State, B(StateActive));
            var handle = new NightLightHandle(store, () => DateTimeOffset.UnixEpoch.AddSeconds(1800000000));
            using var controller = new NightLightController(handle, observeRegistry: false);

            var toggleTask = controller.SetActiveAsync(false);
            var refreshTask = controller.RefreshNowAsync();
            await Task.WhenAll(toggleTask, refreshTask);
            AssertEqual(false, controller.CurrentSnapshot.Active, "refresh after off keeps off");

            store.EnqueueReadFault(_ => new NightLightException(NightLightErrorKind.Registry, "Temporary read fault"));
            await controller.RefreshNowAsync();
            AssertTrue(controller.LastError is not null, "read fault reported");

            await controller.RefreshNowAsync();
            AssertEqual<string?>(null, controller.LastError, "subsequent external read cleared transient error");
        });

        Test("controller dispose clears an active preview", async () =>
        {
            var store = new MemoryStore()
                .With(NightLightRegistryRecord.Settings, B(SettingsLive))
                .With(NightLightRegistryRecord.State, B(StateInactive));
            var handle = new NightLightHandle(store, () => DateTimeOffset.UnixEpoch.AddSeconds(1800000000));
            var controller = new NightLightController(
                handle,
                observeRegistry: false,
                adjustmentDebounce: TimeSpan.FromSeconds(5),
                previewHold: TimeSpan.FromMilliseconds(1));

            await controller.BeginOrContinueAdjustmentAsync(55);
            AssertEqual(true, Settings(store).IsPreviewing, "preview active before dispose");

            controller.Dispose();
            AssertEqual(false, Settings(store).IsPreviewing, "dispose cleared active preview");
        });

        Test("controller dispose persists mid-adjustment floors even if cleanup fails and tolerates post-dispose calls", async () =>
        {
            var store = new MemoryStore()
                .With(NightLightRegistryRecord.Settings, B(SettingsLive))
                .With(NightLightRegistryRecord.State, B(StateActive));
            var saved = new List<(ulong Settings, ulong State)>();
            var clock = new FakeClock(DateTimeOffset.UnixEpoch.AddSeconds(1800000000));
            var handle = new NightLightHandle(store, clock.Now);
            var controller = new NightLightController(
                handle,
                persistFloors: (s, st) => saved.Add((s, st)),
                observeRegistry: false,
                adjustmentDebounce: TimeSpan.FromSeconds(5),
                previewHold: TimeSpan.FromMilliseconds(1));

            await controller.BeginOrContinueAdjustmentAsync(50);
            ulong afterStart = handle.HighestSettingsTimestamp;
            await controller.BeginOrContinueAdjustmentAsync(60);
            ulong afterContinue = handle.HighestSettingsTimestamp;
            AssertTrue(afterContinue > afterStart, "timestamp advanced on continue step");

            // Fail EndPreviewIfNeeded during Dispose and confirm floors from the continue step are still persisted.
            store.EnqueueWriteFault((rec, _) => rec == NightLightRegistryRecord.Settings
                ? new NightLightException(NightLightErrorKind.Registry, "Dispose cleanup failed")
                : null);

            controller.Dispose();
            AssertTrue(saved.Count > 0 && saved[^1].Settings >= afterContinue, "dispose persisted latest settings floor");

            // Post-dispose calls complete cleanly without throwing.
            await controller.SetActiveAsync(false);
            await controller.BeginOrContinueAdjustmentAsync(70);
            await controller.FinishAdjustmentNowAsync();
            await controller.ToggleAsync();
            await controller.AdjustByAsync(2);
        });

        Test("handle retries torn reads up to three attempts", () =>
        {
            var (store, handle, _) = MakeHandle();
            store.EnqueueReadOverride(_ => [0x43, 0x42, 0x01]);
            store.EnqueueReadOverride(_ => [0x43, 0x42, 0x01, 0x00, 0xCF]);

            var settings = handle.ReadSettings();
            AssertEqual(2790, settings.ColorTemperatureKelvin, "succeeded on third attempt");

            store.EnqueueReadOverride(_ => [0x43, 0x42, 0x01]);
            store.EnqueueReadOverride(_ => [0x43, 0x42, 0x01]);
            store.EnqueueReadOverride(_ => [0x43, 0x42, 0x01]);
            Throws<NightLightException>(() => handle.ReadSettings(), "exhausted read retries");
        });

        Test("Bond codec handles 2-byte field IDs, negative ZigZag, unknown containers, and rejects StopBase or deep nesting", () =>
        {
            var writer = new CompactBinaryWriter();
            writer.WriteMarshaledHeader();
            writer.WriteStruct(new UnknownFields(), fields =>
            {
                fields.Int16(1, -1);
                fields.Int16(2, short.MinValue);
                fields.Int32(3, -1);
                fields.Int32(4, int.MinValue);
                fields.Int32(300, -123456);
                // Unknown container types: String (1000), WString (1001), List (1002), Set (1003), Map (1004), Struct (1005)
                fields.Field(1000, BondType.String, w => { w.WriteUInt64(3); w.WriteBytes("abc"u8); });
                fields.Field(1001, BondType.WString, w => { w.WriteUInt64(2); w.WriteBytes([0x41, 0x00, 0x42, 0x00]); });
                fields.Field(1002, BondType.List, w => { w.WriteListHeader(BondType.UInt8, 2); w.WriteByte(1); w.WriteByte(2); });
                fields.Field(1003, BondType.Set, w => { w.WriteListHeader(BondType.Bool, 1); w.WriteBool(true); });
                fields.Field(1004, BondType.Map, w =>
                {
                    w.WriteByte((byte)BondType.UInt8);
                    w.WriteByte((byte)BondType.Int32);
                    w.WriteUInt64(1);
                    w.WriteByte(7);
                    w.WriteInt32(-42);
                });
                fields.Struct(1005, new UnknownFields(), nested => nested.Bool(2, true));
                fields.UInt64(65535, 9876543210UL);
            });

            byte[] encoded = writer.ToArray();
            var reader = new CompactBinaryReader(encoded);
            reader.ReadMarshaledHeader();

            short? f1 = null, f2 = null;
            int? f3 = null, f4 = null, f300 = null;
            ulong? f65535 = null;
            var unknown = new UnknownFields();
            reader.ReadFields((r, id, type) =>
            {
                switch (id)
                {
                    case 1: f1 = r.ReadInt16(); break;
                    case 2: f2 = r.ReadInt16(); break;
                    case 3: f3 = r.ReadInt32(); break;
                    case 4: f4 = r.ReadInt32(); break;
                    case 300: f300 = r.ReadInt32(); break;
                    case 65535: f65535 = r.ReadUInt64(); break;
                    default: unknown.Capture(r, id, type); break;
                }
            });
            reader.ExpectEnd();

            AssertEqual((short)-1, f1!.Value, "Int16 -1");
            AssertEqual(short.MinValue, f2!.Value, "Int16.MinValue");
            AssertEqual(-1, f3!.Value, "Int32 -1");
            AssertEqual(int.MinValue, f4!.Value, "Int32.MinValue");
            AssertEqual(-123456, f300!.Value, "2-byte field ID 300");
            AssertEqual(9876543210UL, f65535!.Value, "2-byte field ID 65535");
            AssertEqual(6, unknown.Count, "6 unknown container fields captured");

            var rewriter = new CompactBinaryWriter();
            rewriter.WriteMarshaledHeader();
            rewriter.WriteStruct(unknown, fields =>
            {
                fields.Int16(1, f1.Value);
                fields.Int16(2, f2.Value);
                fields.Int32(3, f3.Value);
                fields.Int32(4, f4.Value);
                fields.Int32(300, f300.Value);
                fields.UInt64(65535, f65535.Value);
            });
            BytesEqual(encoded, rewriter.ToArray(), "Bond edge cases round-trip byte-for-byte");

            // StopBase rejected at top-level ReadFields.
            byte[] withStopBase = [0x43, 0x42, 0x01, 0x00, 0x01, 0x00];
            Throws<BondFormatException>(() =>
            {
                var r = new CompactBinaryReader(withStopBase);
                r.ReadMarshaledHeader();
                r.ReadFields((_, _, _) => { });
            }, "StopBase rejected");

            // Excessive nesting rejected.
            var deep = new List<byte> { 0x43, 0x42, 0x01, 0x00 };
            for (int i = 0; i < 70; i++)
            {
                deep.Add(0x2A); // field 1, Struct
            }

            for (int i = 0; i < 71; i++)
            {
                deep.Add(0x00);
            }

            Throws<BondFormatException>(() =>
            {
                var r = new CompactBinaryReader(deep.ToArray());
                r.ReadMarshaledHeader();
                var u = new UnknownFields();
                r.ReadFields((rr, id, type) => u.Capture(rr, id, type));
            }, "excessive nesting rejected");
        });

        Test("wheel delta accumulator handles fractional, multi-notch, reversal, and reset", () =>
        {
            var acc = new WheelDeltaAccumulator();
            AssertEqual(0, acc.Accumulate(0), "zero delta");
            AssertEqual(1, acc.Accumulate(120), "single positive notch");
            AssertEqual(-1, acc.Accumulate(-120), "single negative notch");
            AssertEqual(3, acc.Accumulate(360), "multi-notch flick");
            AssertEqual(-2, acc.Accumulate(-240), "negative multi-notch");

            // Fractional touchpad deltas.
            AssertEqual(0, acc.Accumulate(30), "30/120");
            AssertEqual(0, acc.Accumulate(30), "60/120");
            AssertEqual(0, acc.Accumulate(30), "90/120");
            AssertEqual(1, acc.Accumulate(30), "120/120 emits 1 notch");

            // Carry remainder.
            AssertEqual(1, acc.Accumulate(150), "150 emits 1 with 30 remainder");
            AssertEqual(1, acc.Accumulate(90), "30 + 90 emits 1");

            // Direction reversal clears opposite remainder.
            AssertEqual(0, acc.Accumulate(90), "90 positive remainder");
            AssertEqual(0, acc.Accumulate(-30), "reversal drops +90, keeps -30");
            AssertEqual(-1, acc.Accumulate(-90), "-30 + -90 emits -1");

            // Explicit reset.
            AssertEqual(0, acc.Accumulate(90), "90 remainder before reset");
            acc.Reset();
            AssertEqual(0, acc.Accumulate(60), "reset discarded prior 90");
            AssertEqual(1, acc.Accumulate(60), "60 + 60 emits 1");
        });

        Test("controller failed toggle read still cleans owned preview and retries if cleanup fails", async () =>
        {
            // Subcase A: ReadState fails during ToggleAsync; owned preview is cleaned immediately.
            var storeA = new MemoryStore()
                .With(NightLightRegistryRecord.Settings, B(SettingsLive))
                .With(NightLightRegistryRecord.State, B(StateInactive));
            var handleA = new NightLightHandle(storeA, () => DateTimeOffset.UnixEpoch.AddSeconds(1800000000));
            using (var controllerA = new NightLightController(
                       handleA,
                       observeRegistry: false,
                       adjustmentDebounce: TimeSpan.FromMilliseconds(60),
                       previewHold: TimeSpan.FromMilliseconds(1),
                       previewRetryDelay: TimeSpan.FromMilliseconds(25)))
            {
                await controllerA.BeginOrContinueAdjustmentAsync(70);
                AssertEqual(true, Settings(storeA).IsPreviewing, "preview active");

                storeA.EnqueueReadFault(rec => rec == NightLightRegistryRecord.State
                    ? new NightLightException(NightLightErrorKind.Registry, "Transient state read failure")
                    : null);

                await controllerA.ToggleAsync();
                AssertTrue(controllerA.LastError is not null, "toggle read error preserved");
                AssertEqual(false, Settings(storeA).IsPreviewing, "owned preview cleared despite toggle read failure");
                AssertEqual(false, controllerA.CurrentSnapshot.Previewing, "snapshot reflects cleared preview");
            }

            // Subcase B: ReadState fails AND immediate preview cleanup fails; bounded retry clears preview.
            var storeB = new MemoryStore()
                .With(NightLightRegistryRecord.Settings, B(SettingsLive))
                .With(NightLightRegistryRecord.State, B(StateInactive));
            var handleB = new NightLightHandle(storeB, () => DateTimeOffset.UnixEpoch.AddSeconds(1800000000));
            using (var controllerB = new NightLightController(
                       handleB,
                       observeRegistry: false,
                       adjustmentDebounce: TimeSpan.FromMilliseconds(60),
                       previewHold: TimeSpan.FromMilliseconds(1),
                       previewRetryDelay: TimeSpan.FromMilliseconds(25)))
            {
                await controllerB.BeginOrContinueAdjustmentAsync(70);
                storeB.EnqueueReadFault(rec => rec == NightLightRegistryRecord.State
                    ? new NightLightException(NightLightErrorKind.Registry, "Transient state read failure")
                    : null);
                storeB.EnqueueWriteFault((rec, _) => rec == NightLightRegistryRecord.Settings
                    ? new NightLightException(NightLightErrorKind.Registry, "Cleanup failed once")
                    : null);

                await controllerB.ToggleAsync();
                AssertTrue(controllerB.LastError is not null, "toggle read error reported");
                AssertEqual(true, Settings(storeB).IsPreviewing, "preview still active after first failed cleanup");

                await WaitUntilAsync(() => !controllerB.CurrentSnapshot.Previewing, 1500, "retry clears owned preview after failed toggle");
                AssertEqual(false, Settings(storeB).IsPreviewing, "stored preview cleared by bounded retry");
                AssertEqual<string?>(null, controllerB.LastError, "error cleared once retry succeeded");
            }
        });

        Test("controller mid-adjustment unavailability resets gesture state and recovery cleans leftover preview", async () =>
        {
            var store = new MemoryStore()
                .With(NightLightRegistryRecord.Settings, B(SettingsLive))
                .With(NightLightRegistryRecord.State, B(StateInactive));
            var handle = new NightLightHandle(store, () => DateTimeOffset.UnixEpoch.AddSeconds(1800000000));
            using var controller = new NightLightController(
                handle,
                observeRegistry: false,
                adjustmentDebounce: TimeSpan.FromSeconds(5),
                previewHold: TimeSpan.FromMilliseconds(1));

            await controller.BeginOrContinueAdjustmentAsync(70);
            AssertEqual(true, controller.CurrentSnapshot.Active, "active at 70%");
            AssertEqual(true, controller.CurrentSnapshot.Previewing, "previewing at 70%");

            int writesBeforeUnusable = store.Writes.Count;
            store.ReplaceWithoutLogging(NightLightRegistryRecord.State, B(StateUnusable));

            await controller.BeginOrContinueAdjustmentAsync(75);
            AssertEqual(writesBeforeUnusable, store.Writes.Count, "no settings write once state is unusable");
            AssertEqual(false, controller.IsSupported, "controller became unsupported");

            await controller.FinishAdjustmentNowAsync();
            AssertEqual(writesBeforeUnusable, store.Writes.Count, "finish performs no writes while unusable");

            // Restore usable inactive state and refresh: leftover preview must be cleaned and gesture reset.
            store.ReplaceWithoutLogging(NightLightRegistryRecord.State, B(StateInactive));
            await controller.RefreshNowAsync();
            AssertEqual(true, controller.IsSupported, "controller recovered");
            AssertEqual(false, controller.CurrentSnapshot.Previewing, "leftover preview cleared on recovery");
            AssertEqual(false, Settings(store).IsPreviewing, "stored preview cleared on recovery");
            AssertEqual<string?>(null, controller.LastError, "availability error cleared on recovery");

            // Next relative adjustment must start a fresh gesture and turn Night Light on.
            await controller.AdjustByAsync(2);
            await controller.FinishAdjustmentNowAsync();
            AssertEqual(true, controller.CurrentSnapshot.Active, "next gesture properly activated Night Light");
            AssertEqual(72, controller.CurrentSnapshot.StrengthPercent, "70% + 2% = 72%");
            AssertEqual(false, controller.CurrentSnapshot.Previewing, "preview ended cleanly");
        });

        Test("controller relative wheel adjustment reads authoritative strength before starting", async () =>
        {
            var store = new MemoryStore()
                .With(NightLightRegistryRecord.Settings, B(SettingsLive)) // 58% (3426 K)
                .With(NightLightRegistryRecord.State, B(StateActive));
            var handle = new NightLightHandle(store, () => DateTimeOffset.UnixEpoch.AddSeconds(1800000000));
            using var controller = new NightLightController(
                handle,
                observeRegistry: false,
                adjustmentDebounce: TimeSpan.FromSeconds(5),
                previewHold: TimeSpan.FromMilliseconds(1));

            AssertEqual(58, controller.CurrentSnapshot.StrengthPercent, "initial cached 58%");

            // External writer changes settings to 75% without notifying the controller yet.
            var external = SettingsRecord.FromBytes(B(SettingsLive));
            external.SetColorTemperature(StrengthMapping.KelvinFromStrength(75));
            store.ReplaceWithoutLogging(NightLightRegistryRecord.Settings, external.ToBytes());

            await controller.AdjustByAsync(2);
            AssertEqual(77, controller.CurrentSnapshot.StrengthPercent, "started from authoritative 75%, not cached 58%");
            await controller.FinishAdjustmentNowAsync();
        });

        Test("controller no-op finish does not clear a prior write error", async () =>
        {
            var store = new MemoryStore()
                .With(NightLightRegistryRecord.Settings, B(SettingsLive))
                .With(NightLightRegistryRecord.State, B(StateInactive));
            var handle = new NightLightHandle(store, () => DateTimeOffset.UnixEpoch.AddSeconds(1800000000));
            using var controller = new NightLightController(
                handle,
                observeRegistry: false,
                adjustmentDebounce: TimeSpan.FromSeconds(5),
                previewHold: TimeSpan.FromMilliseconds(1));

            store.EnqueueWriteFault((rec, _) => rec == NightLightRegistryRecord.State
                ? new NightLightException(NightLightErrorKind.Registry, "Activation denied")
                : null);

            await controller.BeginOrContinueAdjustmentAsync(55);
            AssertTrue(controller.LastError is not null, "activation error set");

            await controller.FinishAdjustmentNowAsync();
            AssertTrue(controller.LastError is not null, "no-op finish preserved activation error");
        });

        Test("controller reconciles preview ownership after exhausted retries when another writer clears preview", async () =>
        {
            var store = new MemoryStore()
                .With(NightLightRegistryRecord.Settings, B(SettingsLive))
                .With(NightLightRegistryRecord.State, B(StateInactive));
            var handle = new NightLightHandle(store, () => DateTimeOffset.UnixEpoch.AddSeconds(1800000000));
            using var controller = new NightLightController(
                handle,
                observeRegistry: false,
                adjustmentDebounce: TimeSpan.FromSeconds(5),
                previewHold: TimeSpan.FromMilliseconds(1),
                previewRetryDelay: TimeSpan.FromMilliseconds(15));

            await controller.BeginOrContinueAdjustmentAsync(60);

            int cleanupFailures = 0;
            for (int i = 0; i < 4; i++)
            {
                store.EnqueueWriteFault((rec, _) =>
                {
                    if (rec == NightLightRegistryRecord.Settings)
                    {
                        Interlocked.Increment(ref cleanupFailures);
                        return new NightLightException(NightLightErrorKind.Registry, "Persistent cleanup failure");
                    }

                    return null;
                });
            }

            await controller.FinishAdjustmentNowAsync();
            await WaitUntilAsync(() => Volatile.Read(ref cleanupFailures) == 4, 1500, "initial plus 3 bounded retries");
            await Task.Delay(50);
            AssertEqual(4, Volatile.Read(ref cleanupFailures), "bounded at 4 total cleanup attempts");
            AssertTrue(controller.LastError is not null, "cleanup error still active");

            // External writer clears preview; refresh reconciles ownership and clears the stale error.
            store.ReplaceWithoutLogging(NightLightRegistryRecord.Settings, B(SettingsLive));
            await controller.RefreshNowAsync();
            AssertEqual(false, controller.CurrentSnapshot.Previewing, "preview observed off");
            AssertEqual<string?>(null, controller.LastError, "stale cleanup error cleared after external preview clear");
        });

        Test("controller accelerates polling immediately when registry watcher fails", async () =>
        {
            var store = new MemoryStore()
                .With(NightLightRegistryRecord.Settings, B(SettingsLive))
                .With(NightLightRegistryRecord.State, B(StateInactive));
            var handle = new NightLightHandle(store, () => DateTimeOffset.UnixEpoch.AddSeconds(1800000000));

            Action? triggerFailure = null;
            FakeWatcher? watcher = null;
            using var controller = new NightLightController(
                handle,
                persistFloors: null,
                observeRegistry: true,
                syncContext: null,
                adjustmentDebounce: null,
                previewHold: null,
                healthyPollInterval: TimeSpan.FromSeconds(30),
                fallbackPollInterval: TimeSpan.FromMilliseconds(35),
                recoveryPollInterval: TimeSpan.FromMilliseconds(35),
                previewRetryDelay: null,
                watcherFactory: (_, onFailed) =>
                {
                    triggerFailure = onFailed;
                    watcher = new FakeWatcher();
                    return watcher;
                });

            AssertTrue(triggerFailure is not null, "watcher started");

            // Simulate watcher TryRearm failure, then make an external state change.
            triggerFailure!();
            AssertTrue(watcher!.Disposed, "failed watcher disposed");

            store.ReplaceWithoutLogging(NightLightRegistryRecord.State, B(StateActive));
            await WaitUntilAsync(() => controller.CurrentSnapshot.Active, 1000, "fallback polling picked up external change");
            AssertEqual(true, controller.CurrentSnapshot.Active, "active detected via accelerated fallback poll");
        });

        Test("controller availability loss during first adjustment resets gesture and cleans on recovery", async () =>
        {
            var store = new MemoryStore()
                .With(NightLightRegistryRecord.Settings, B(SettingsLive))
                .With(NightLightRegistryRecord.State, B(StateInactive));
            var handle = new NightLightHandle(store, () => DateTimeOffset.UnixEpoch.AddSeconds(1800000000));
            using var controller = new NightLightController(
                handle,
                observeRegistry: false,
                adjustmentDebounce: TimeSpan.FromSeconds(5),
                previewHold: TimeSpan.FromMilliseconds(1));

            // Simulate state turning unusable right after the first preview write completes, before ReadSnapshot().
            bool switched = false;
            store.SetBeforeWrite((rec, _) =>
            {
                if (!switched && rec == NightLightRegistryRecord.Settings)
                {
                    switched = true;
                    store.ReplaceWithoutLogging(NightLightRegistryRecord.State, B(StateUnusable));
                }
            });

            await controller.BeginOrContinueAdjustmentAsync(70);
            store.SetBeforeWrite(null);
            AssertEqual(false, controller.IsSupported, "controller detected unavailability after first write");

            // Restore usable inactive state and recover: leftover preview must be cleared and next gesture must activate.
            store.ReplaceWithoutLogging(NightLightRegistryRecord.State, B(StateInactive));
            await controller.RefreshNowAsync();
            AssertEqual(true, controller.IsSupported, "controller recovered");
            AssertEqual(false, controller.CurrentSnapshot.Previewing, "leftover preview cleared on recovery");
            AssertEqual(false, Settings(store).IsPreviewing, "stored preview cleared on recovery");
            AssertEqual<string?>(null, controller.LastError, "error cleared on recovery");

            await controller.AdjustByAsync(2);
            await controller.FinishAdjustmentNowAsync();
            AssertEqual(true, controller.CurrentSnapshot.Active, "next adjustment activated Night Light");
            AssertEqual(72, controller.CurrentSnapshot.StrengthPercent, "70% + 2% = 72%");
        });

        Test("controller failed recovery preview cleanup retains error and completes via bounded retry", async () =>
        {
            var store = new MemoryStore();
            var handle = new NightLightHandle(store, () => DateTimeOffset.UnixEpoch.AddSeconds(1800000000));
            using var controller = new NightLightController(
                handle,
                observeRegistry: false,
                adjustmentDebounce: TimeSpan.FromSeconds(5),
                previewHold: TimeSpan.FromMilliseconds(1),
                previewRetryDelay: TimeSpan.FromMilliseconds(60));

            AssertEqual(false, controller.IsSupported, "initially unavailable");

            store.With(NightLightRegistryRecord.Settings, B(SettingsPreviewing))
                .With(NightLightRegistryRecord.State, B(StateInactive));
            store.EnqueueWriteFault((rec, _) => rec == NightLightRegistryRecord.Settings
                ? new NightLightException(NightLightErrorKind.Registry, "Transient recovery cleanup failure")
                : null);

            await controller.RefreshNowAsync();
            AssertEqual(true, controller.IsSupported, "controller recovered support");
            AssertEqual(true, controller.CurrentSnapshot.Previewing, "preview still active after failed cleanup");
            AssertTrue(controller.LastError is not null, "cleanup error recorded");

            // An immediate refresh before retry fires must NOT clear the error while preview is still active.
            await controller.RefreshNowAsync();
            AssertTrue(controller.LastError is not null, "refresh did not prematurely clear error while preview remained");

            await WaitUntilAsync(() => !controller.CurrentSnapshot.Previewing, 1500, "bounded retry cleared recovery preview");
            AssertEqual(false, Settings(store).IsPreviewing, "stored preview cleared");
            AssertEqual<string?>(null, controller.LastError, "error cleared after retry succeeded");
        });

        Test("controller preview retry publishes fresh snapshot even when another writer already cleared preview", async () =>
        {
            var store = new MemoryStore()
                .With(NightLightRegistryRecord.Settings, B(SettingsLive))
                .With(NightLightRegistryRecord.State, B(StateInactive));
            var handle = new NightLightHandle(store, () => DateTimeOffset.UnixEpoch.AddSeconds(1800000000));
            using var controller = new NightLightController(
                handle,
                observeRegistry: false,
                adjustmentDebounce: TimeSpan.FromSeconds(5),
                previewHold: TimeSpan.FromMilliseconds(1),
                previewRetryDelay: TimeSpan.FromMilliseconds(60));

            await controller.BeginOrContinueAdjustmentAsync(70);
            AssertEqual(70, controller.CurrentSnapshot.StrengthPercent, "cached 70%");

            store.EnqueueWriteFault((rec, _) => rec == NightLightRegistryRecord.Settings
                ? new NightLightException(NightLightErrorKind.Registry, "Initial cleanup failed")
                : null);
            await controller.FinishAdjustmentNowAsync();
            AssertEqual(true, controller.CurrentSnapshot.Previewing, "cached preview still on");

            // Another writer changes strength back to 58% and clears preview before the retry executes.
            store.ReplaceWithoutLogging(NightLightRegistryRecord.Settings, B(SettingsLive));

            await WaitUntilAsync(() => !controller.CurrentSnapshot.Previewing, 1500, "retry observed external preview clear");
            AssertEqual(58, controller.CurrentSnapshot.StrengthPercent, "snapshot refreshed to external 58%");
            AssertEqual<string?>(null, controller.LastError, "error cleared once preview observed off");
        });

        Test("tray icon callback routes middle-click independently of left-click and context menu", () =>
        {
            RunOnSta(() =>
            {
                using var trayIcon = new TrayIcon();
                int activates = 0;
                int middleClicks = 0;
                int contextMenus = 0;

                trayIcon.Activated += () => activates++;
                trayIcon.MiddleClicked += () => middleClicks++;
                trayIcon.ContextMenuRequested += () => contextMenus++;

                IntPtr hwnd = trayIcon.HiddenWindowHandle;
                void SendCallback(uint notification)
                {
                    var message = Message.Create(
                        hwnd,
                        0x8001,
                        IntPtr.Zero,
                        (IntPtr)((1 << 16) | (int)notification));
                    AssertTrue(trayIcon.ProcessWindowMessage(ref message), $"callback 0x{notification:X4} handled");
                }

                SendCallback(0x0207); // WM_MBUTTONDOWN
                AssertEqual(0, middleClicks, "middle-down alone does not toggle");

                SendCallback(0x0208); // WM_MBUTTONUP
                AssertEqual(1, middleClicks, "middle-up fires MiddleClicked");
                AssertEqual(0, activates, "middle-up does not fire Activated");
                AssertEqual(0, contextMenus, "middle-up does not fire ContextMenuRequested");

                SendCallback(0x0209); // WM_MBUTTONDBLCLK
                SendCallback(0x0208); // WM_MBUTTONUP
                AssertEqual(2, middleClicks, "second middle-click release toggles again");

                SendCallback(0x0400); // NIN_SELECT
                AssertEqual(1, activates, "NIN_SELECT fires Activated");
                AssertEqual(2, middleClicks, "NIN_SELECT does not fire MiddleClicked");

                SendCallback(0x007B); // WM_CONTEXTMENU
                AssertEqual(1, contextMenus, "WM_CONTEXTMENU fires ContextMenuRequested");
                AssertEqual(2, middleClicks, "WM_CONTEXTMENU does not fire MiddleClicked");

                trayIcon.Dispose();
                SendCallback(0x0208); // WM_MBUTTONUP after dispose
                AssertEqual(2, middleClicks, "disposed tray icon ignores middle-click");
            });
        });

        Test("toggle switch snaps mid-animation, reverses cleanly, respects reduced motion, and exposes accessibility", () =>
        {
            RunOnSta(() =>
            {
                using var toggle = new ToggleSwitch
                {
                    AnimationsEnabledOverride = () => true,
                };
                _ = toggle.Handle;

                int progressEvents = 0;
                toggle.ProgressChanged += (_, _) => progressEvents++;

                // Same-target non-animated snap must complete an unfinished animation immediately.
                toggle.SetOn(true, animate: true);
                AssertEqual(true, toggle.IsOn, "target set to on");
                AssertEqual(0f, toggle.Progress, "animation started from 0");
                toggle.SetOn(true, animate: false);
                AssertEqual(1f, toggle.Progress, "same-target non-animated snap reaches 1");
                AssertEqual(1, progressEvents, "snap notifies once");

                // Redundant snap at rest must not emit extra notifications.
                toggle.SetOn(true, animate: false);
                AssertEqual(1, progressEvents, "settled snap does not re-notify");

                // Focus / enabled changes must not emit spurious ProgressChanged events.
                toggle.Enabled = false;
                toggle.Enabled = true;
                AssertEqual(1, progressEvents, "enabled toggle does not emit ProgressChanged");

                // Mid-flight reversal starts from current intermediate progress and settles cleanly.
                toggle.SetOn(false, animate: true);
                PumpStaUntil(() => toggle.Progress is > 0f and < 1f, 800, "animation reached mid-flight");
                float mid = toggle.Progress;
                toggle.SetOn(true, animate: true);
                AssertTrue(toggle.Progress >= mid - 0.001f, "reversal preserved in-flight progress");
                PumpStaUntil(() => toggle.Progress == 1f, 800, "reversal settled at 1");

                // Reduced motion bypasses animation even when animate: true.
                int beforeReduced = progressEvents;
                toggle.AnimationsEnabledOverride = () => false;
                toggle.SetOn(false, animate: true);
                AssertEqual(0f, toggle.Progress, "reduced motion snapped to 0");
                AssertEqual(beforeReduced + 1, progressEvents, "reduced motion emitted single snap event");

                // Accessibility checked state and value track toggle state.
                AssertEqual(AccessibleRole.CheckButton, toggle.AccessibilityObject.Role, "check button role");
                AssertEqual("Off", toggle.AccessibilityObject.Value, "off accessible value");
                AssertTrue((toggle.AccessibilityObject.State & AccessibleStates.Checked) == 0, "unchecked when off");

                toggle.AccessibilityObject.DoDefaultAction();
                AssertEqual(true, toggle.IsOn, "default action toggled on");
                AssertEqual("On", toggle.AccessibilityObject.Value, "on accessible value");
                AssertTrue((toggle.AccessibilityObject.State & AccessibleStates.Checked) != 0, "checked when on");
            });
        });

        Test("slider accepts exact active-amount endpoints, sanitizes non-finite inputs, and exposes accessible value", () =>
        {
            RunOnSta(() =>
            {
                using var slider = new NightLightSlider();
                _ = slider.Handle;

                slider.ActiveAmount = 0.0004f;
                AssertEqual(0.0004f, slider.ActiveAmount, "near-zero intermediate accepted");
                slider.ActiveAmount = 0f;
                AssertEqual(0f, slider.ActiveAmount, "exact zero endpoint accepted even within 0.001");

                slider.ActiveAmount = 0.9996f;
                AssertEqual(0.9996f, slider.ActiveAmount, "near-one intermediate accepted");
                slider.ActiveAmount = 1f;
                AssertEqual(1f, slider.ActiveAmount, "exact one endpoint accepted even within 0.001");

                slider.ActiveAmount = float.NaN;
                AssertEqual(0f, slider.ActiveAmount, "NaN sanitized to 0");
                slider.ActiveAmount = 0.5f;
                slider.ActiveAmount = float.PositiveInfinity;
                AssertEqual(0f, slider.ActiveAmount, "+Inf sanitized to 0");
                slider.ActiveAmount = 0.5f;
                slider.ActiveAmount = float.NegativeInfinity;
                AssertEqual(0f, slider.ActiveAmount, "-Inf sanitized to 0");

                slider.Value = 58;
                AssertEqual(AccessibleRole.Slider, slider.AccessibilityObject.Role, "slider role");
                AssertEqual("58%", slider.AccessibilityObject.Value, "slider accessible value");
            });
        });

        Test("app tile and hint icons render across active amounts, palettes, and degenerate dimensions", () =>
        {
            using var bitmap = new Bitmap(64, 64, PixelFormat.Format32bppArgb);
            using var graphics = Graphics.FromImage(bitmap);

            foreach (bool isLight in new[] { false, true })
            {
                ThemePalette palette = ThemePalette.For(isLight);
                foreach (float amount in new[] { 0f, 0.5f, 1f, float.NaN })
                {
                    graphics.Clear(Color.Transparent);
                    NightArt.DrawAppTile(graphics, new RectangleF(2, 2, 60, 60), 16f, isLight, amount);
                    AssertTrue(bitmap.GetPixel(32, 32).A > 0, $"tile painted for light={isLight} amount={amount}");

                    NightArt.DrawScrollHintIcon(graphics, new RectangleF(4, 4, 26, 34), palette, amount);
                    NightArt.DrawRightClickHintIcon(graphics, new RectangleF(34, 4, 26, 34), palette, amount);
                }

                // Degenerate dimensions must be no-ops or borderless without throwing.
                NightArt.DrawAppTile(graphics, new RectangleF(0, 0, 0, 0), 0f, isLight, 0.5f);
                NightArt.DrawAppTile(graphics, new RectangleF(0, 0, -5, 10), 2f, isLight, 0.5f);
                NightArt.DrawAppTile(graphics, new RectangleF(0, 0, 1f, 1f), 0.5f, isLight, 0.5f);
                NightArt.DrawAppTile(graphics, new RectangleF(0, 0, 1.5f, 1.5f), 0.5f, isLight, 0f);
            }
        });

        Test("tray lamp icon renders across native DPI sizes and distinguishes on from off", () =>
        {
            foreach (bool isLight in new[] { false, true })
            {
                ThemePalette palette = ThemePalette.For(isLight);
                foreach (int size in new[] { 16, 20, 24, 32, 64 })
                {
                    using var onIcon = NightArt.CreateTrayIcon(on: true, palette, size);
                    using var offIcon = NightArt.CreateTrayIcon(on: false, palette, size);
                    AssertEqual(size, onIcon.Width, $"on icon width {size} light={isLight}");
                    AssertEqual(size, offIcon.Width, $"off icon width {size} light={isLight}");

                    using var onBmp = onIcon.ToBitmap();
                    using var offBmp = offIcon.ToBitmap();
                    // Shade interior is filled when on and hollow when off.
                    Color onCenter = onBmp.GetPixel(size / 2, (int)Math.Round(size * (8.5 / 24.0)));
                    Color offCenter = offBmp.GetPixel(size / 2, (int)Math.Round(size * (8.5 / 24.0)));
                    AssertTrue(onCenter.A > 200, $"lit shade filled at {size}px light={isLight}");
                    AssertEqual((byte)0, offCenter.A, $"off shade hollow at {size}px light={isLight}");
                }
            }
        });

        Test("flyout version label strips build metadata and falls back cleanly", () =>
        {
            AssertEqual("v1.1.0", NightTrayPanel.FormatVersionLabel("1.1.0+8205c4f", new Version(1, 0, 0, 0)), "strips +sha");
            AssertEqual("v1.1.0", NightTrayPanel.FormatVersionLabel("v1.1.0+abc", null), "preserves leading v");
            AssertEqual("v1.1.0-rc.1", NightTrayPanel.FormatVersionLabel("1.1.0-rc.1+sha", null), "preserves prerelease");
            AssertEqual("v1.1.0", NightTrayPanel.FormatVersionLabel("   ", new Version(1, 1, 0, 0)), "blank falls back to assembly version");
            AssertEqual("v1.1.2", NightTrayPanel.FormatVersionLabel("+onlymeta", new Version(1, 1, 2, 0)), "empty pre-plus falls back");
            AssertEqual(string.Empty, NightTrayPanel.FormatVersionLabel(null, null), "null inputs return empty");
        });

        Test("flyout closes with snapped toggle progress and snaps monochrome when availability is lost", () =>
        {
            RunOnSta(() =>
            {
                var clock = new FakeClock(DateTimeOffset.UnixEpoch.AddSeconds(1800000000));
                var store = new MemoryStore()
                    .With(NightLightRegistryRecord.Settings, B(SettingsLive))
                    .With(NightLightRegistryRecord.State, B(StateActive));
                var handle = new NightLightHandle(store, clock.Now);
                using var controller = new NightLightController(handle, observeRegistry: false);
                using var panel = new NightTrayPanel(controller);
                _ = panel.Handle;

                panel.ToggleControl.AnimationsEnabledOverride = () => true;
                AssertEqual(1f, panel.ToggleControl.Progress, "initially active progress is 1");
                AssertEqual(1f, panel.SliderControl.ActiveAmount, "initially active slider amount is 1");

                // Closing the panel mid-animation must snap back to settled state and stop animating.
                panel.ToggleControl.SetOn(false, animate: true);
                AssertEqual(1f, panel.ToggleControl.Progress, "animation started from 1");
                panel.ClosePanel();
                AssertEqual(1f, panel.ToggleControl.Progress, "ClosePanel snapped toggle back to active endpoint");
                AssertEqual(1f, panel.SliderControl.ActiveAmount, "ClosePanel synced slider active amount");

                // Losing availability must snap disabled controls directly to monochrome (0).
                store.ReplaceWithoutLogging(NightLightRegistryRecord.State, B(StateUnusable));
                Task refresh = controller.RefreshNowAsync();
                PumpStaUntil(() => refresh.IsCompleted && !panel.ToggleControl.Enabled, 1500, "panel observed unavailable state");
                AssertEqual(0f, panel.ToggleControl.Progress, "unavailable state snapped toggle progress to 0");
                AssertEqual(0f, panel.SliderControl.ActiveAmount, "unavailable state snapped slider to monochrome");
            });
        });
    }

    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        var sta = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });

        sta.SetApartmentState(ApartmentState.STA);
        sta.Start();
        sta.Join();

        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    private static void PumpStaUntil(Func<bool> condition, int timeoutMs, string context)
    {
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.ElapsedMilliseconds < timeoutMs)
        {
            Application.DoEvents();
            if (condition())
            {
                return;
            }

            Thread.Sleep(5);
        }

        throw new Exception($"{context}: timed out after {timeoutMs} ms");
    }

    private sealed class FakeWatcher : IDisposable
    {
        public bool Disposed { get; private set; }

        public void Dispose() => Disposed = true;
    }

    private static (MemoryStore Store, NightLightHandle Handle, FakeClock Clock) MakeHandle()
    {
        var clock = new FakeClock(DateTimeOffset.UnixEpoch.AddSeconds(1800000000));
        var store = new MemoryStore()
            .With(NightLightRegistryRecord.Settings, B(SettingsSetHours))
            .With(NightLightRegistryRecord.State, B(StateInactive));
        var handle = new NightLightHandle(store, clock.Now);
        return (store, handle, clock);
    }

    private static SettingsRecord Settings(MemoryStore store)
    {
        return SettingsRecord.FromBytes(store.Read(NightLightRegistryRecord.Settings));
    }

    private static StateRecord State(MemoryStore store)
    {
        return StateRecord.FromBytes(store.Read(NightLightRegistryRecord.State));
    }

    private static void Test(string name, Action body)
    {
        Tests.Add((name, () =>
        {
            body();
            return Task.CompletedTask;
        }));
    }

    private static void Test(string name, Func<Task> body)
    {
        Tests.Add((name, body));
    }

    private static byte[] B(string hex)
    {
        var clean = new StringBuilder(hex.Length);
        foreach (char c in hex)
        {
            if (char.IsAsciiHexDigit(c))
            {
                clean.Append(c);
            }
        }

        return Convert.FromHexString(clean.ToString());
    }

    private static string X(byte[] data) => Convert.ToHexString(data);

    private static void BytesEqual(byte[] expected, byte[] actual, string context)
    {
        if (!expected.AsSpan().SequenceEqual(actual))
        {
            throw new Exception($"{context}: expected {X(expected)}, got {X(actual)}");
        }
    }

    private static void AssertEqual<T>(T expected, T actual, string context)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new Exception($"{context}: expected {expected}, got {actual}");
        }
    }

    private static void AssertTrue(bool condition, string context)
    {
        if (!condition)
        {
            throw new Exception($"{context}: condition was false");
        }
    }

    private static void Throws<TException>(Action action, string context)
        where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }
        catch (Exception ex)
        {
            throw new Exception($"{context}: expected {typeof(TException).Name}, got {ex.GetType().Name}: {ex.Message}");
        }

        throw new Exception($"{context}: expected {typeof(TException).Name}, but nothing was thrown");
    }

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs, string context)
    {
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.ElapsedMilliseconds < timeoutMs)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(10);
        }

        throw new Exception($"{context}: timed out after {timeoutMs} ms");
    }
}
