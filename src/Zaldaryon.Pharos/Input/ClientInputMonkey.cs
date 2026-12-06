using System.Text.Json;
using System.Text.Json.Serialization;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.Memory;
using Zaldaryon.Pharos.Reporting;
using Zaldaryon.Pharos.UI;

namespace Zaldaryon.Pharos.Input;

[Flags]
/// <summary>The kinds of real client input a seeded monkey may send.</summary>
public enum MonkeyInput
{
    /// <summary>Do not generate input.</summary>
    None = 0,
    /// <summary>Press registered game and mod hotkeys, except session-ending bindings.</summary>
    Hotkeys = 1,
    /// <summary>Click visible interactive GUI elements.</summary>
    GuiClicks = 2,
    /// <summary>Click slots in open inventories with left or right mouse input.</summary>
    Slots = 4,
    /// <summary>Type short strings into visible text fields.</summary>
    Typing = 8,
    /// <summary>Send a mouse-wheel event at a seeded screen position.</summary>
    Scroll = 16,
    /// <summary>Move the mouse to a seeded screen position.</summary>
    MouseMove = 32,
    /// <summary>All supported input kinds.</summary>
    All = Hotkeys | GuiClicks | Slots | Typing | Scroll | MouseMove,
}

/// <summary>The kind of one recorded monkey action.</summary>
public enum MonkeyEventKind
{
    /// <summary>Advance one client frame when no interactive action is available.</summary>
    Frame,
    /// <summary>Press a registered hotkey.</summary>
    Hotkey,
    /// <summary>Click a visible GUI element.</summary>
    GuiClick,
    /// <summary>Click a visible inventory slot.</summary>
    SlotClick,
    /// <summary>Type text into a GUI text field.</summary>
    TypeText,
    /// <summary>Scroll the mouse wheel.</summary>
    Scroll,
    /// <summary>Move the mouse.</summary>
    MouseMove,
    /// <summary>Close the recorded open dialogs as the stuck-input recovery step.</summary>
    RecoverCloseDialogs,
}

/// <summary>One input action recorded at the frame where it was sent.</summary>
public sealed record MonkeyEvent
{
    /// <summary>The frame offset from the start of the run.</summary>
    public long Frame { get; init; }
    /// <summary>The input action to replay.</summary>
    public MonkeyEventKind Kind { get; init; }
    /// <summary>The hotkey code, for a hotkey event.</summary>
    public string? Code { get; init; }
    /// <summary>The GUI dialog containing the target.</summary>
    public string? Dialog { get; init; }
    /// <summary>The dialog types the recovery step attempts to close.</summary>
    public IReadOnlyList<string> Dialogs { get; init; } = [];
    /// <summary>The GUI composer containing the target.</summary>
    public string? Composer { get; init; }
    /// <summary>The GUI element or slot-grid key.</summary>
    public string? ElementKey { get; init; }
    /// <summary>The generated text, for a text-input event.</summary>
    public string? Text { get; init; }
    /// <summary>The screen X coordinate.</summary>
    public int X { get; init; }
    /// <summary>The screen Y coordinate.</summary>
    public int Y { get; init; }
    /// <summary>The global open-inventory slot index.</summary>
    public int SlotIndex { get; init; }
    /// <summary>The wheel delta.</summary>
    public int ScrollDelta { get; init; }
    /// <summary>How many frames a hotkey is held.</summary>
    public int HoldFrames { get; init; } = 1;
    /// <summary>The mouse button for a click event.</summary>
    public VirtualMouseButton Button { get; init; } = VirtualMouseButton.Left;
    /// <summary>Whether the Shift modifier is held for a slot click.</summary>
    public bool Shift { get; init; }
    /// <summary>Whether the Control modifier is held for a slot click.</summary>
    public bool Ctrl { get; init; }
    /// <summary>Whether the Alt modifier is held for a slot click.</summary>
    public bool Alt { get; init; }
}

/// <summary>A versioned, replayable sequence of client input.</summary>
/// <param name="Version">The event format version.</param>
/// <param name="Seed">The seed used to create the sequence.</param>
/// <param name="Events">The ordered input events.</param>
public sealed record MonkeyInputLog(int Version, int Seed, IReadOnlyList<MonkeyEvent> Events)
{
    /// <summary>The currently supported input-log format.</summary>
    public const int CurrentVersion = 1;

    /// <summary>The maximum number of extra frames the run waited for off-screen dialog animations.</summary>
    public int DialogSettleFrames { get; init; } = 60;
}

/// <summary>Options for seeded input against an engine-mode client.</summary>
public sealed record MonkeyOptions
{
    /// <summary>The seed for event selection and input values.</summary>
    public int Seed { get; init; }
    /// <summary>How many input actions to send. The maximum is 100,000.</summary>
    public int Events { get; init; } = 500;
    /// <summary>Which input kinds to generate.</summary>
    public MonkeyInput Kinds { get; init; } = MonkeyInput.All;
    /// <summary>An optional filter for hotkeys, applied after the session-ending deny list.</summary>
    public System.Func<HotkeyInfo, bool>? HotkeyFilter { get; init; }
    /// <summary>Additional hotkey codes the run and replay must not send.</summary>
    public IReadOnlyList<string> ForbidHotkeys { get; init; } = [];
    /// <summary>Checks to run after every event.</summary>
    public IReadOnlyList<MonkeyInvariant> Invariants { get; init; } = [];
    /// <summary>Close non-HUD dialogs after this many events with no eligible requested hotkey, GUI, slot or typing target; zero disables recovery.</summary>
    public int RecoverAfterEvents { get; init; } = 8;
    /// <summary>Extra client frames to allow a dialog to finish animating when its visible layout is temporarily off-screen.</summary>
    public int DialogSettleFrames { get; init; } = 60;
}

/// <summary>A failed invariant or input action, with the recorded frame and event.</summary>
/// <param name="Frame">The frame offset from the start of the run.</param>
/// <param name="Invariant">The invariant or input stage that failed.</param>
/// <param name="Message">The failure detail.</param>
/// <param name="Event">The input that preceded the failure, when one was recorded.</param>
public sealed record MonkeyViolation(long Frame, string Invariant, string Message, MonkeyEvent? Event);

/// <summary>Result of a seeded input run or replay.</summary>
/// <param name="Input">The sequence that ran.</param>
/// <param name="Violations">The failures observed while it ran.</param>
/// <param name="ArtifactPath">The saved event log when a failure occurred.</param>
public sealed record MonkeyReport(MonkeyInputLog Input, IReadOnlyList<MonkeyViolation> Violations, string? ArtifactPath)
{
    /// <summary>Whether all actions and invariants passed.</summary>
    public bool Passed => Violations.Count == 0;
    /// <summary>How many events were run.</summary>
    public int EventCount => Input.Events.Count;

    /// <inheritdoc />
    public override string ToString()
    {
        if (Passed) return $"Input monkey passed: seed {Input.Seed}, {EventCount} event(s).";

        string artifactStatus = ArtifactPath != null
            ? $" Replay: {ArtifactPath}"
            : Violations.FirstOrDefault(violation => violation.Invariant == "artifact") is { } artifact
                ? $" Replay log was not saved: {artifact.Message}"
                : string.Empty;
        return $"Input monkey failed: seed {Input.Seed}, {EventCount} event(s). {Violations[0].Invariant}: {Violations[0].Message}{artifactStatus}";
    }
}

/// <summary>Read-only state available to a monkey invariant after each input event.</summary>
public sealed class MonkeyCheckContext
{
    internal MonkeyCheckContext(
        HeadlessClient client,
        MonkeyEvent input,
        IReadOnlyList<LogEntry> newErrors,
        GlResourceReport? glResources,
        IReadOnlyDictionary<string, int> inventoryBefore,
        IReadOnlyDictionary<string, int> inventoryAfter,
        bool inventoryScopeChanged = false)
    {
        Client = client;
        Event = input;
        NewErrors = newErrors;
        GlResources = glResources;
        InventoryBefore = inventoryBefore;
        InventoryAfter = inventoryAfter;
        InventoryScopeChanged = inventoryScopeChanged;
    }

    /// <summary>The client that received input.</summary>
    public HeadlessClient Client { get; }
    /// <summary>The event checked by this invariant evaluation.</summary>
    public MonkeyEvent Event { get; }
    /// <summary>Client log errors recorded since the run began.</summary>
    public IReadOnlyList<LogEntry> NewErrors { get; }
    /// <summary>The current OpenGL resource report, when tracking was requested.</summary>
    public GlResourceReport? GlResources { get; }
    /// <summary>Item counts in the player's and open inventories before this event.</summary>
    public IReadOnlyDictionary<string, int> InventoryBefore { get; }
    /// <summary>Item counts in the player's and open inventories after this event.</summary>
    public IReadOnlyDictionary<string, int> InventoryAfter { get; }
    internal bool InventoryScopeChanged { get; }
}

/// <summary>A named check evaluated after each input event. Return null when it passes.</summary>
public sealed class MonkeyInvariant
{
    private readonly System.Func<MonkeyCheckContext, string?> _check;

    /// <summary>Creates a custom invariant.</summary>
    /// <param name="name">A stable name included in failure reports.</param>
    /// <param name="check">Returns null when the event passes, or a failure message.</param>
    public MonkeyInvariant(string name, System.Func<MonkeyCheckContext, string?> check)
        : this(name, check, requiresGlTracking: false, requiresInventorySnapshot: false)
    {
    }

    internal MonkeyInvariant(string name, System.Func<MonkeyCheckContext, string?> check, bool requiresGlTracking, bool requiresInventorySnapshot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(check);
        Name = name;
        _check = check;
        RequiresGlTracking = requiresGlTracking;
        RequiresInventorySnapshot = requiresInventorySnapshot;
    }

    /// <summary>The stable name included in a failure report.</summary>
    public string Name { get; }
    internal bool RequiresGlTracking { get; }
    internal bool RequiresInventorySnapshot { get; }
    internal string? Check(MonkeyCheckContext context) => _check(context);
}

/// <summary>Standard checks for seeded client input.</summary>
public static class MonkeyInvariants
{
    /// <summary>Fails on any new client error or fatal log entry.</summary>
    public static MonkeyInvariant NoNewErrors { get; } = new(
        "no-logged-errors",
        context => context.NewErrors.FirstOrDefault()?.ToString());

    /// <summary>Fails on new client errors except messages containing an allowed fragment.</summary>
    public static MonkeyInvariant NoLoggedErrors(IEnumerable<string> allowed)
    {
        ArgumentNullException.ThrowIfNull(allowed);
        string[] fragments = [.. allowed];
        return new MonkeyInvariant("no-unexpected-logged-errors", context =>
            context.NewErrors.FirstOrDefault(entry => !fragments.Any(fragment =>
                entry.Message.Contains(fragment, StringComparison.OrdinalIgnoreCase)))?.ToString());
    }

    /// <summary>Fails when the client leaves the world.</summary>
    public static MonkeyInvariant ClientJoined { get; } = new(
        "client-joined",
        context => context.Client.IsJoined ? null : "The client left the joined world.");

    /// <summary>Fails when a visible composer in a non-HUD dialog extends outside the client window.</summary>
    public static MonkeyInvariant AllDialogsOnScreen { get; } = new(
        "dialogs-on-screen",
        context =>
        {
            try
            {
                foreach (DialogLayout layout in (context.Client.Ui ?? throw new InvalidOperationException("The client GUI is unavailable.")).Snapshot().Layouts
                    .Where(layout => !layout.Dialog.StartsWith("Hud", StringComparison.Ordinal)))
                {
                    Assertions.PharosAssert.DialogOnScreen(layout);
                }

                return null;
            }
            catch (Exception exception)
            {
                return exception.Message;
            }
        });

    /// <summary>Tracks OpenGL resources for the run and fails on objects left live by input.</summary>
    public static MonkeyInvariant NoGlLeaks { get; } = new(
        "gl-leaks",
        context => context.GlResources == null
            ? "OpenGL tracking was not enabled for this invariant."
            : context.GlResources.HasLeaks ? context.GlResources.ToString() : null,
        requiresGlTracking: true,
        requiresInventorySnapshot: false);

    /// <summary>Fails when item counts change across the player's and currently open inventories.</summary>
    /// <remarks>Skips a comparison when an inventory opens or closes during the event because the snapshots cover different scopes.</remarks>
    public static MonkeyInvariant ItemsConserved { get; } = new(
        "items-conserved",
        context =>
        {
            if (context.InventoryScopeChanged) return null;

            foreach (string code in context.InventoryBefore.Keys.Concat(context.InventoryAfter.Keys).Distinct(StringComparer.Ordinal))
            {
                int before = context.InventoryBefore.GetValueOrDefault(code);
                int after = context.InventoryAfter.GetValueOrDefault(code);
                if (before != after) return $"{code} changed from {before} to {after} across open inventories.";
            }

            return null;
        },
        requiresGlTracking: false,
        requiresInventorySnapshot: true);

    /// <summary>Fails on new error or fatal log entries from <paramref name="modId"/>.</summary>
    public static MonkeyInvariant NoLoggedErrors(string modId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modId);
        return new MonkeyInvariant($"no-logged-errors:{modId}",
        context =>
        {
            LogEntry? error = context.NewErrors.FirstOrDefault(entry =>
                string.Equals(entry.Source, modId, StringComparison.OrdinalIgnoreCase));
            return error?.ToString();
        });
    }
}

/// <summary>
/// Runs seeded keyboard and mouse input through an engine-mode client. Every action is recorded
/// with its frame and can be replayed from a <c>.pharosinput</c> file.
/// </summary>
public sealed class ClientInputMonkey
{
    private sealed record InventorySnapshot(IReadOnlyDictionary<string, int> Totals, HashSet<IInventory> Inventories);

    private sealed class BoundedMemoryStream(long limit) : MemoryStream
    {
        private void EnsureCapacity(int count)
        {
            if (Length + count > limit)
                throw new InvalidDataException($"Input log is larger than {limit} bytes.");
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            EnsureCapacity(count);
            base.Write(buffer, offset, count);
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            EnsureCapacity(buffer.Length);
            base.Write(buffer);
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            EnsureCapacity(count);
            return base.WriteAsync(buffer, offset, count, cancellationToken);
        }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            EnsureCapacity(buffer.Length);
            return base.WriteAsync(buffer, cancellationToken);
        }
    }

    private const int MaximumEvents = 100_000;
    private const int MaximumDialogSettleFrames = 600;
    private const long MaximumFrameOffset = 10_000_000;
    private const long MaximumLogBytes = 64 * 1024 * 1024;
    private static readonly string[] s_defaultForbid = ["escapemenudialog", "exit", "quit", "stop", "disconnect", "shutdown"];
    private static readonly string[] s_dangerousWords = ["exit", "quit", "stop", "disconnect", "shutdown", "leave game"];
    private static readonly string[] s_textCorpus = ["a", "z", "0", "?", "pharos", "test", " ", "xyz"];
    private static readonly JsonSerializerOptions s_json = CreateJsonOptions();
    private static readonly IReadOnlyDictionary<string, int> EmptyItems = new Dictionary<string, int>();
    private static readonly InventorySnapshot EmptyInventorySnapshot = new(EmptyItems, new HashSet<IInventory>(ReferenceEqualityComparer.Instance));

    private readonly HeadlessClient _client;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private GuiDriver Ui => _client.Ui ?? throw new InvalidOperationException("The client GUI is unavailable.");

    internal ClientInputMonkey(HeadlessClient client) => _client = client;

    /// <summary>Runs a seeded stream of real client input and checks invariants after every event.</summary>
    /// <param name="options">The seed, event count, enabled actions and invariants.</param>
    /// <param name="ct">Cancels the run between input events.</param>
    /// <exception cref="NotSupportedException">The client is not in engine mode.</exception>
    /// <exception cref="InvalidOperationException">The client has not joined a world.</exception>
    public async Task<MonkeyReport> RunAsync(MonkeyOptions options, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ValidateOptions(options);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            RequireEngineClient();
            var random = new SeededRandom(options.Seed);
            long startFrame = _client.FrameController.TotalFrames;
            List<MonkeyEvent> events = [];
            List<MonkeyViolation> violations = [];
            long logSequence = _client.Logs.Sequence;
            IReadOnlyList<MonkeyInvariant> invariants = EffectiveInvariants(options);
            using GlResourceScope? glScope = invariants.Any(invariant => invariant.RequiresGlTracking)
                ? _client.Memory.TrackGlResources()
                : null;
            int nonInteractiveEvents = 0;

            for (int index = 0; index < options.Events; index++)
            {
                ct.ThrowIfCancellationRequested();
                if (!_client.IsJoined)
                {
                    violations.Add(new MonkeyViolation(_client.FrameController.TotalFrames - startFrame,
                        "client-joined", "The client left the joined world.", null));
                    break;
                }

                MonkeyEvent input;
                bool hasInteractiveTarget;
                try
                {
                    (input, hasInteractiveTarget) = CreateEvent(options, random, _client.FrameController.TotalFrames - startFrame);
                    events.Add(input);
                    InventorySnapshot inventoryBefore = invariants.Any(invariant => invariant.RequiresInventorySnapshot)
                        ? CaptureInventorySnapshot()
                        : EmptyInventorySnapshot;
                    await ApplyAsync(input, options, ct).ConfigureAwait(false);
                    await SettleDialogLayoutAsync(input, options.DialogSettleFrames, ct).ConfigureAwait(false);
                    InventorySnapshot inventoryAfter = invariants.Any(invariant => invariant.RequiresInventorySnapshot)
                        ? CaptureInventorySnapshot()
                        : EmptyInventorySnapshot;
                    (logSequence, IReadOnlyList<LogEntry> entries) = _client.Logs.Since(logSequence);
                    IReadOnlyList<LogEntry> newErrors = entries.Where(entry => entry.IsError).ToArray();
                    MonkeyCheckContext context = new(_client, input, newErrors, glScope?.Report(), inventoryBefore.Totals,
                        inventoryAfter.Totals, !inventoryBefore.Inventories.SetEquals(inventoryAfter.Inventories));

                    CheckInvariants(invariants, context, violations);

                    if (violations.Count > 0) break;
                    bool requestedInteractiveKinds = (options.Kinds
                        & (MonkeyInput.Hotkeys | MonkeyInput.GuiClicks | MonkeyInput.Slots | MonkeyInput.Typing)) != 0;
                    nonInteractiveEvents = requestedInteractiveKinds && !hasInteractiveTarget ? nonInteractiveEvents + 1 : 0;
                    if (options.RecoverAfterEvents > 0 && nonInteractiveEvents >= options.RecoverAfterEvents)
                    {
                        string[] dialogs = Ui.OpenDialogs()
                            .Where(dialog => !dialog.Type.StartsWith("Hud", StringComparison.Ordinal))
                            .Select(dialog => dialog.Type)
                            .Distinct(StringComparer.Ordinal)
                            .ToArray();
                        if (dialogs.Length > 0)
                        {
                            if (events.Count >= MaximumEvents) throw new InvalidOperationException("The input log reached its event limit during recovery.");
                            MonkeyEvent recovery = new()
                            {
                                Frame = _client.FrameController.TotalFrames - startFrame,
                                Kind = MonkeyEventKind.RecoverCloseDialogs,
                                Dialogs = dialogs,
                            };
                            events.Add(recovery);
                            InventorySnapshot recoveryBefore = inventoryAfter;
                            await ApplyAsync(recovery, options, ct).ConfigureAwait(false);
                            await SettleDialogLayoutAsync(recovery, options.DialogSettleFrames, ct).ConfigureAwait(false);
                            InventorySnapshot recoveryAfter = invariants.Any(invariant => invariant.RequiresInventorySnapshot)
                                ? CaptureInventorySnapshot()
                                : EmptyInventorySnapshot;
                            (logSequence, IReadOnlyList<LogEntry> recoveryEntries) = _client.Logs.Since(logSequence);
                            MonkeyCheckContext recoveryContext = new(_client, recovery,
                                recoveryEntries.Where(entry => entry.IsError).ToArray(), glScope?.Report(), recoveryBefore.Totals,
                                recoveryAfter.Totals, !recoveryBefore.Inventories.SetEquals(recoveryAfter.Inventories));
                            CheckInvariants(invariants, recoveryContext, violations);
                            if (violations.Count > 0) break;
                        }

                        nonInteractiveEvents = 0;
                    }
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    MonkeyEvent? failed = events.Count > 0 ? events[^1] : null;
                    violations.Add(new MonkeyViolation(failed?.Frame ?? _client.FrameController.TotalFrames - startFrame,
                        "input", $"{exception.GetType().Name}: {exception.Message}", failed));
                    break;
                }
            }

            _client.Input.Reset();
            MonkeyInputLog log = new(MonkeyInputLog.CurrentVersion, options.Seed, events.AsReadOnly())
            {
                DialogSettleFrames = options.DialogSettleFrames,
            };
            (string? artifactPath, string? artifactError) = violations.Count == 0
                ? (null, null)
                : await WriteFailureLogAsync(log, ct).ConfigureAwait(false);
            if (artifactError != null)
                violations.Add(new MonkeyViolation(events.LastOrDefault()?.Frame ?? 0, "artifact", artifactError, events.LastOrDefault()));
            return new MonkeyReport(log, violations.AsReadOnly(), artifactPath);
        }
        finally
        {
            _client.Input.Reset();
            _gate.Release();
        }
    }

    /// <summary>Reads and replays a <c>.pharosinput</c> file.</summary>
    /// <param name="path">The event log to replay.</param>
    /// <param name="options">Optional invariants and additional forbidden hotkeys.</param>
    /// <param name="ct">Cancels reading and replay between events.</param>
    public async Task<MonkeyReport> ReplayAsync(string path, MonkeyOptions? options = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (options != null) ValidateOptions(options);
        return await ReadReplayFileAsync(path, options, ct).ConfigureAwait(false);
    }

    /// <summary>Replays an input log against the current joined client.</summary>
    /// <param name="log">The recorded input events.</param>
    public Task<MonkeyReport> ReplayAsync(MonkeyInputLog log) => ReplayInputAsync(log);

    /// <summary>Replays an input log with optional invariants and cancellation.</summary>
    /// <param name="log">The recorded input events.</param>
    /// <param name="options">Optional invariants and additional forbidden hotkeys.</param>
    /// <param name="ct">Cancels replay between events.</param>
    public async Task<MonkeyReport> ReplayInputAsync(MonkeyInputLog log, MonkeyOptions? options = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(log);
        MonkeyOptions selectedOptions = options ?? new MonkeyOptions
        {
            Seed = log.Seed,
            Events = Math.Max(1, log.Events.Count),
            DialogSettleFrames = log.DialogSettleFrames,
        };
        ValidateOptions(selectedOptions);
        ValidateLog(log);
        MonkeyInputLog selectedLog = log with { DialogSettleFrames = selectedOptions.DialogSettleFrames };
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await ReplayCoreAsync(selectedLog, selectedOptions, ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<MonkeyReport> ReplayCoreAsync(MonkeyInputLog log, MonkeyOptions options, CancellationToken ct)
    {
        try
        {
            RequireEngineClient();
            long startFrame = _client.FrameController.TotalFrames;
            List<MonkeyViolation> violations = [];
            long logSequence = _client.Logs.Sequence;
            IReadOnlyList<MonkeyInvariant> invariants = EffectiveInvariants(options);
            using GlResourceScope? glScope = invariants.Any(invariant => invariant.RequiresGlTracking)
                ? _client.Memory.TrackGlResources()
                : null;

            foreach (MonkeyEvent input in log.Events)
            {
                ct.ThrowIfCancellationRequested();
                while (_client.FrameController.TotalFrames - startFrame < input.Frame)
                {
                    await _client.StepAsync(ct).ConfigureAwait(false);
                }

                if (_client.FrameController.TotalFrames - startFrame != input.Frame)
                {
                    violations.Add(new MonkeyViolation(input.Frame, "replay-frame",
                        "The previous input advanced past this event's recorded frame.", input));
                    break;
                }

                InventorySnapshot inventoryBefore = invariants.Any(invariant => invariant.RequiresInventorySnapshot)
                    ? CaptureInventorySnapshot()
                    : EmptyInventorySnapshot;
                try
                {
                    await ApplyAsync(input, options, ct).ConfigureAwait(false);
                    await SettleDialogLayoutAsync(input, options.DialogSettleFrames, ct).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    violations.Add(new MonkeyViolation(input.Frame, "input", $"{exception.GetType().Name}: {exception.Message}", input));
                    break;
                }

                InventorySnapshot inventoryAfter = invariants.Any(invariant => invariant.RequiresInventorySnapshot)
                    ? CaptureInventorySnapshot()
                    : EmptyInventorySnapshot;
                (logSequence, IReadOnlyList<LogEntry> entries) = _client.Logs.Since(logSequence);
                IReadOnlyList<LogEntry> newErrors = entries.Where(entry => entry.IsError).ToArray();
                MonkeyCheckContext context = new(_client, input, newErrors, glScope?.Report(), inventoryBefore.Totals,
                    inventoryAfter.Totals, !inventoryBefore.Inventories.SetEquals(inventoryAfter.Inventories));
                CheckInvariants(invariants, context, violations);

                if (violations.Count > 0) break;
            }

            (string? artifactPath, string? artifactError) = violations.Count == 0
                ? (null, null)
                : await WriteFailureLogAsync(log, ct).ConfigureAwait(false);
            if (artifactError != null)
                violations.Add(new MonkeyViolation(log.Events.LastOrDefault()?.Frame ?? 0, "artifact", artifactError, log.Events.LastOrDefault()));
            return new MonkeyReport(log, violations.AsReadOnly(), artifactPath);
        }
        finally
        {
            _client.Input.Reset();
        }
    }

    /// <summary>
    /// Removes input events while a caller resets the scenario and checks whether each candidate
    /// still fails. Resetting between candidates is required because GUI input changes live state.
    /// </summary>
    public async Task<MonkeyInputLog> ShrinkAsync(
        string path,
        System.Func<CancellationToken, Task> resetAsync,
        System.Func<MonkeyReport, bool>? stillFails = null,
        MonkeyOptions? options = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(resetAsync);
        MonkeyInputLog source = await ReadLogAsync(path, ct).ConfigureAwait(false);
        stillFails ??= report => !report.Passed;
        MonkeyOptions selectedOptions = options ?? new MonkeyOptions
        {
            Seed = source.Seed,
            Events = Math.Max(1, source.Events.Count),
            DialogSettleFrames = source.DialogSettleFrames,
        };
        ValidateOptions(selectedOptions);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            List<MonkeyEvent> current = [.. source.Events];

            async Task<bool> ReproducesAsync(IReadOnlyList<MonkeyEvent> candidate)
            {
                await resetAsync(ct).ConfigureAwait(false);
                MonkeyInputLog candidateLog = source with { Events = candidate.ToArray() };
                ValidateLog(candidateLog);
                MonkeyReport report = await ReplayCoreAsync(candidateLog, selectedOptions, ct).ConfigureAwait(false);
                return stillFails(report);
            }

            if (!await ReproducesAsync(current).ConfigureAwait(false))
            {
                throw new InvalidOperationException("The original input log no longer reproduces the failure.");
            }

            int granularity = 2;
            while (current.Count >= 2)
            {
                ct.ThrowIfCancellationRequested();
                int chunkSize = (int)Math.Ceiling(current.Count / (double)granularity);
                bool reduced = false;
                for (int start = 0; start < current.Count; start += chunkSize)
                {
                    List<MonkeyEvent> candidate = current.Where((_, index) => index < start || index >= start + chunkSize).ToList();
                    if (candidate.Count == 0 || !await ReproducesAsync(candidate).ConfigureAwait(false)) continue;
                    current = candidate;
                    granularity = Math.Max(2, granularity - 1);
                    reduced = true;
                    break;
                }

                if (reduced) continue;
                if (granularity >= current.Count) break;
                granularity = Math.Min(current.Count, granularity * 2);
            }

            MonkeyInputLog minimized = source with
            {
                Events = current.AsReadOnly(),
                DialogSettleFrames = selectedOptions.DialogSettleFrames,
            };
            string minimizedPath = Path.ChangeExtension(Path.GetFullPath(path), ".minimized.pharosinput");
            await WriteLogAsync(minimizedPath, minimized, ct).ConfigureAwait(false);
            return minimized;
        }
        finally
        {
            _client.Input.Reset();
            _gate.Release();
        }
    }

    private async Task<MonkeyReport> ReadReplayFileAsync(string path, MonkeyOptions? options, CancellationToken ct)
    {
        MonkeyInputLog log = await ReadLogAsync(path, ct).ConfigureAwait(false);
        MonkeyOptions selectedOptions = options ?? new MonkeyOptions
        {
            Seed = log.Seed,
            Events = Math.Max(1, log.Events.Count),
            DialogSettleFrames = log.DialogSettleFrames,
        };
        ValidateOptions(selectedOptions);
        return await ReplayInputAsync(log, selectedOptions, ct).ConfigureAwait(false);
    }

    private void RequireEngineClient()
    {
        if (!_client.IsEngineMode) throw new NotSupportedException("Seeded input requires an engine-mode client.");
        if (!_client.IsJoined) throw new InvalidOperationException("Seeded input requires a client that has joined a world.");
    }

    private static void ValidateOptions(MonkeyOptions options)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.Events);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.Events, MaximumEvents);
        ArgumentOutOfRangeException.ThrowIfNegative(options.RecoverAfterEvents);
        if (options.DialogSettleFrames is < 0 or > MaximumDialogSettleFrames)
            throw new ArgumentOutOfRangeException(nameof(options.DialogSettleFrames),
                $"Dialog settle frames must be between 0 and {MaximumDialogSettleFrames}.");
        if (options.Kinds == MonkeyInput.None || (options.Kinds & ~MonkeyInput.All) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Choose one or more supported input kinds.");
        }

        ArgumentNullException.ThrowIfNull(options.ForbidHotkeys);
        ArgumentNullException.ThrowIfNull(options.Invariants);
    }

    private static void ValidateLog(MonkeyInputLog log)
    {
        if (log.Version != MonkeyInputLog.CurrentVersion)
            throw new InvalidDataException($"Input log version {log.Version} is not supported (expected {MonkeyInputLog.CurrentVersion}).");
        ArgumentNullException.ThrowIfNull(log.Events);
        if (log.Events.Count > MaximumEvents)
            throw new InvalidDataException($"Input log has {log.Events.Count} events; the limit is {MaximumEvents}.");
        if (log.DialogSettleFrames is < 0 or > MaximumDialogSettleFrames)
            throw new InvalidDataException($"Input log dialog settle frames must be between 0 and {MaximumDialogSettleFrames}.");

        long previousFrame = -1;
        foreach (MonkeyEvent input in log.Events)
        {
            ArgumentNullException.ThrowIfNull(input);
            if (!Enum.IsDefined(input.Kind)) throw new InvalidDataException($"Input log has unknown event kind '{input.Kind}'.");
            if (input.Frame < 0 || input.Frame < previousFrame) throw new InvalidDataException("Input log frames must be non-negative and ordered.");
            if (input.Frame > MaximumFrameOffset) throw new InvalidDataException($"Input log frame offset exceeds {MaximumFrameOffset}.");
            if (input.Text?.Length > 128) throw new InvalidDataException("Input log text events are limited to 128 characters.");
            if (input.Text?.IndexOfAny(['\r', '\n']) >= 0) throw new InvalidDataException("Text events cannot submit a line or command.");
            if (input.Kind == MonkeyEventKind.Hotkey && string.IsNullOrWhiteSpace(input.Code)) throw new InvalidDataException("Hotkey events need a code.");
            if (input.Kind == MonkeyEventKind.RecoverCloseDialogs
                && (input.Dialogs == null || input.Dialogs.Count == 0 || input.Dialogs.Count > 64 || input.Dialogs.Any(string.IsNullOrWhiteSpace)))
                throw new InvalidDataException("Recovery events need between 1 and 64 dialog types.");
            if ((input.Kind is MonkeyEventKind.GuiClick or MonkeyEventKind.TypeText)
                && (string.IsNullOrWhiteSpace(input.Dialog) || string.IsNullOrWhiteSpace(input.Composer) || string.IsNullOrWhiteSpace(input.ElementKey)))
                throw new InvalidDataException($"{input.Kind} events need a dialog and element key.");
            if ((input.Kind is MonkeyEventKind.GuiClick or MonkeyEventKind.SlotClick) && !Enum.IsDefined(input.Button))
                throw new InvalidDataException($"{input.Kind} events have an unknown mouse button.");
            if (input.Kind == MonkeyEventKind.Hotkey && input.HoldFrames is < 1 or > 60)
                throw new InvalidDataException("Hotkey hold frames must be between 1 and 60.");
            if (input.Kind == MonkeyEventKind.TypeText && input.Text?.TrimStart().StartsWith('/') == true)
                throw new InvalidDataException("Text events cannot begin a chat command.");
            previousFrame = input.Frame;
        }
    }

    private (MonkeyEvent Event, bool HasInteractiveTarget) CreateEvent(MonkeyOptions options, SeededRandom random, long frame)
    {
        List<MonkeyInput> available = [];
        IReadOnlyList<HotkeyInfo> hotkeys = [];
        IReadOnlyList<GuiElementInfo> clickable = [];
        IReadOnlyList<GuiElementInfo> textInputs = [];
        IReadOnlyList<SlotInputTarget> slots = [];

        if ((options.Kinds & MonkeyInput.Hotkeys) != 0 && (hotkeys = SafeHotkeys(options)).Count > 0) available.Add(MonkeyInput.Hotkeys);
        if ((options.Kinds & MonkeyInput.GuiClicks) != 0 && (clickable = ClickableElements()).Count > 0) available.Add(MonkeyInput.GuiClicks);
        if ((options.Kinds & MonkeyInput.Slots) != 0 && (slots = Ui.Slots.MonkeyTargets()).Count > 0) available.Add(MonkeyInput.Slots);
        if ((options.Kinds & MonkeyInput.Typing) != 0 && (textInputs = TextInputs()).Count > 0) available.Add(MonkeyInput.Typing);
        if ((options.Kinds & MonkeyInput.Scroll) != 0) available.Add(MonkeyInput.Scroll);
        if ((options.Kinds & MonkeyInput.MouseMove) != 0) available.Add(MonkeyInput.MouseMove);
        if (available.Count == 0) return (new MonkeyEvent { Frame = frame, Kind = MonkeyEventKind.Frame }, false);

        MonkeyInput selected = available[random.Next(available.Count)];
        MonkeyEvent input = selected switch
        {
            MonkeyInput.Hotkeys => new MonkeyEvent
            {
                Frame = frame,
                Kind = MonkeyEventKind.Hotkey,
                Code = hotkeys[random.Next(hotkeys.Count)].Code,
                HoldFrames = random.Next(1, 4),
            },
            MonkeyInput.GuiClicks => CreateGuiClick(frame, random, clickable),
            MonkeyInput.Slots => CreateSlotClick(frame, random, slots),
            MonkeyInput.Typing => CreateTextInput(frame, random, textInputs),
            MonkeyInput.Scroll => CreateScroll(frame, random),
            MonkeyInput.MouseMove => CreateMouseMove(frame, random),
            _ => new MonkeyEvent { Frame = frame, Kind = MonkeyEventKind.Frame },
        };
        bool hasInteractiveTarget = available.Any(kind => kind is MonkeyInput.Hotkeys or MonkeyInput.GuiClicks
            or MonkeyInput.Slots or MonkeyInput.Typing);
        return (input, hasInteractiveTarget);
    }

    private IReadOnlyList<HotkeyInfo> SafeHotkeys(MonkeyOptions options) => _client.Hotkeys.All()
        .Where(hotkey => !IsForbiddenHotkey(hotkey.Code, options)
            && hotkey.Current.Key != GlKeys.Escape
            && !(hotkey.Current.Alt && hotkey.Current.Key == GlKeys.F4)
            && (options.HotkeyFilter?.Invoke(hotkey) ?? true))
        .ToArray();

    private static bool IsForbiddenHotkey(string code, MonkeyOptions options) =>
        s_defaultForbid.Any(word => code.Contains(word, StringComparison.OrdinalIgnoreCase))
        || options.ForbidHotkeys.Contains(code, StringComparer.OrdinalIgnoreCase);

    private IReadOnlyList<GuiElementInfo> ClickableElements() => Ui.OpenDialogs()
        .Where(dialog => !dialog.Type.StartsWith("Hud", StringComparison.Ordinal))
        .SelectMany(dialog => TryElements(dialog.Type))
        .Where(element => element.IsInteractive && !element.IsClipped && IsOnScreen(element) && !IsForbiddenElement(element))
        .ToArray();

    private IReadOnlyList<GuiElementInfo> TextInputs() => ClickableElements()
        .Where(element => element.Type.Contains("TextInput", StringComparison.Ordinal)
            || element.Type.Contains("NumberInput", StringComparison.Ordinal))
        .ToArray();

    private IReadOnlyList<GuiElementInfo> TryElements(string dialog)
    {
        try { return Ui.Elements(dialog); }
        catch (InvalidOperationException) { return []; }
    }

    private bool IsOnScreen(GuiElementInfo element)
    {
        int width = _client.Platform.WindowSize.Width;
        int height = _client.Platform.WindowSize.Height;
        return element.Width > 1 && element.Height > 1 && element.X >= 0 && element.Y >= 0
            && element.X + element.Width <= width && element.Y + element.Height <= height;
    }

    private static bool IsForbiddenElement(GuiElementInfo element)
    {
        if (element.Dialog.Equals("GuiDialogEscapeMenu", StringComparison.OrdinalIgnoreCase)
            && (ContainsWord(element.Key, "menu") || ContainsWord(element.Text, "menu"))) return true;
        return s_dangerousWords.Any(word => ContainsWord(element.Key, word) || ContainsWord(element.Text, word));
    }

    private static bool ContainsWord(string? value, string word) =>
        value?.Contains(word, StringComparison.OrdinalIgnoreCase) == true;

    private static MonkeyEvent CreateGuiClick(long frame, SeededRandom random, IReadOnlyList<GuiElementInfo> elements)
    {
        GuiElementInfo element = elements[random.Next(elements.Count)];
        (int x, int y) = element.Center;
        return new MonkeyEvent
        {
            Frame = frame,
            Kind = MonkeyEventKind.GuiClick,
            Dialog = element.Dialog,
            Composer = element.Composer,
            ElementKey = element.Key,
            X = x,
            Y = y,
            Button = random.Next(2) == 0 ? VirtualMouseButton.Left : VirtualMouseButton.Right,
        };
    }

    private static MonkeyEvent CreateSlotClick(long frame, SeededRandom random, IReadOnlyList<SlotInputTarget> slots)
    {
        SlotInputTarget slot = slots[random.Next(slots.Count)];
        return new MonkeyEvent
        {
            Frame = frame,
            Kind = MonkeyEventKind.SlotClick,
            SlotIndex = slot.Index,
            Dialog = slot.Dialog,
            ElementKey = slot.GridKey,
            X = slot.X,
            Y = slot.Y,
            Button = random.Next(2) == 0 ? VirtualMouseButton.Left : VirtualMouseButton.Right,
            Shift = random.Next(5) == 0,
            Ctrl = random.Next(9) == 0,
        };
    }

    private static MonkeyEvent CreateTextInput(long frame, SeededRandom random, IReadOnlyList<GuiElementInfo> elements)
    {
        GuiElementInfo element = elements[random.Next(elements.Count)];
        string text = s_textCorpus[random.Next(s_textCorpus.Length)];
        return new MonkeyEvent
        {
            Frame = frame,
            Kind = MonkeyEventKind.TypeText,
            Dialog = element.Dialog,
            Composer = element.Composer,
            ElementKey = element.Key,
            X = element.Center.X,
            Y = element.Center.Y,
            Text = text,
        };
    }

    private MonkeyEvent CreateScroll(long frame, SeededRandom random)
    {
        int width = Math.Max(1, _client.Platform.WindowSize.Width);
        int height = Math.Max(1, _client.Platform.WindowSize.Height);
        int delta = random.Next(2) == 0 ? -120 : 120;
        return new MonkeyEvent { Frame = frame, Kind = MonkeyEventKind.Scroll, X = random.Next(width), Y = random.Next(height), ScrollDelta = delta };
    }

    private MonkeyEvent CreateMouseMove(long frame, SeededRandom random)
    {
        int width = Math.Max(1, _client.Platform.WindowSize.Width);
        int height = Math.Max(1, _client.Platform.WindowSize.Height);
        return new MonkeyEvent { Frame = frame, Kind = MonkeyEventKind.MouseMove, X = random.Next(width), Y = random.Next(height) };
    }

    private async Task ApplyAsync(MonkeyEvent input, MonkeyOptions options, CancellationToken ct)
    {
        switch (input.Kind)
        {
            case MonkeyEventKind.Frame:
                await _client.StepAsync(ct).ConfigureAwait(false);
                break;
            case MonkeyEventKind.Hotkey:
                if (input.Code == null || IsForbiddenHotkey(input.Code, options))
                    throw new InvalidDataException($"Hotkey '{input.Code}' is forbidden during a monkey run.");
                HotkeyInfo hotkey = _client.Hotkeys.Require(input.Code);
                if (options.HotkeyFilter?.Invoke(hotkey) == false)
                    throw new InvalidDataException($"Hotkey '{input.Code}' is excluded by the configured filter.");
                await _client.Hotkeys.PressAsync(input.Code, input.HoldFrames, ct).ConfigureAwait(false);
                break;
            case MonkeyEventKind.GuiClick:
                EnsureSafeGuiTarget(input);
                _client.Input.Click(input.X, input.Y, input.Button);
                await _client.StepAsync(ct).ConfigureAwait(false);
                break;
            case MonkeyEventKind.SlotClick:
                if (input.SlotIndex < 0) throw new InvalidDataException("Slot events need a non-negative slot index.");
                SlotInputTarget? target = Ui.Slots.MonkeyTargets().FirstOrDefault(slot => slot.Index == input.SlotIndex);
                if (target == null || target.Dialog != input.Dialog || target.GridKey != input.ElementKey || target.X != input.X || target.Y != input.Y)
                    throw new InvalidDataException("The recorded inventory slot is no longer open at its recorded position.");
                await Ui.Slots.ClickAsync(input.SlotIndex, input.Button, input.Shift, input.Ctrl, input.Alt).ConfigureAwait(false);
                break;
            case MonkeyEventKind.TypeText:
                EnsureSafeGuiTarget(input);
                if (input.Text?.TrimStart().StartsWith('/') == true || input.Text?.IndexOfAny(['\r', '\n']) >= 0)
                    throw new InvalidDataException("Text events cannot submit a line or command.");
                if (input.Text == null || input.Text.Length > 128) throw new InvalidDataException("Text events need at most 128 characters.");
                _client.Input.Click(input.X, input.Y, VirtualMouseButton.Left);
                _client.Input.TypeText(input.Text);
                await _client.StepAsync(ct).ConfigureAwait(false);
                break;
            case MonkeyEventKind.Scroll:
                if (input.ScrollDelta is 0 or < -1200 or > 1200) throw new InvalidDataException("Scroll delta must be between -1200 and 1200 and cannot be zero.");
                EnsureScreenCoordinates(input);
                _client.Input.InjectMouseMove(input.X, input.Y);
                _client.Input.InjectScroll(input.ScrollDelta);
                await _client.StepAsync(ct).ConfigureAwait(false);
                break;
            case MonkeyEventKind.MouseMove:
                EnsureScreenCoordinates(input);
                _client.Input.InjectMouseMove(input.X, input.Y);
                await _client.StepAsync(ct).ConfigureAwait(false);
                break;
            case MonkeyEventKind.RecoverCloseDialogs:
                CloseDialogs(input.Dialogs);
                break;
            default:
                throw new InvalidDataException($"Unsupported input event kind '{input.Kind}'.");
        }
    }

    private async Task SettleDialogLayoutAsync(MonkeyEvent input, int maxFrames, CancellationToken ct)
    {
        MonkeyCheckContext context = new(_client, input, [], null, EmptyItems, EmptyItems);
        for (int frame = 0; ; frame++)
        {
            if (MonkeyInvariants.AllDialogsOnScreen.Check(context) == null || frame == maxFrames) return;
            await _client.StepAsync(ct).ConfigureAwait(false);
        }
    }

    private void EnsureSafeGuiTarget(MonkeyEvent input)
    {
        if (string.IsNullOrWhiteSpace(input.Dialog) || string.IsNullOrWhiteSpace(input.ElementKey))
            throw new InvalidDataException($"{input.Kind} events need a dialog and element key.");
        GuiElementInfo? element = Ui.Elements(input.Dialog).FirstOrDefault(element =>
            element.Composer == input.Composer && element.Key == input.ElementKey);
        if (element == null || !element.IsInteractive || element.IsClipped || !IsOnScreen(element) || IsForbiddenElement(element)
            || input.X < element.X || input.Y < element.Y || input.X >= element.X + element.Width || input.Y >= element.Y + element.Height)
            throw new InvalidDataException($"GUI target '{input.Dialog}/{input.ElementKey}' is unavailable or forbidden.");
    }

    private void EnsureScreenCoordinates(MonkeyEvent input)
    {
        if (input.X < 0 || input.Y < 0 || input.X >= _client.Platform.WindowSize.Width || input.Y >= _client.Platform.WindowSize.Height)
            throw new InvalidDataException($"Input coordinates ({input.X},{input.Y}) are outside the client window.");
    }

    private void CloseDialogs(IReadOnlyList<string> requestedDialogs)
    {
        for (int pass = 0; pass < 16; pass++)
        {
            string[] dialogs = requestedDialogs.Where(Ui.IsOpen).Reverse().ToArray();
            if (dialogs.Length == 0) return;
            bool closed = false;
            foreach (string dialog in dialogs)
            {
                try { closed |= Ui.Close(dialog); }
                catch (InvalidOperationException) { }
            }

            if (!closed) break;
        }

        string[] stillOpen = requestedDialogs.Where(Ui.IsOpen).ToArray();
        if (stillOpen.Length > 0)
            throw new InvalidOperationException($"Recovery could not close dialog(s): {string.Join(", ", stillOpen)}.");
    }

    private InventorySnapshot CaptureInventorySnapshot() => _client.RunOnClientThread(() =>
    {
        IPlayerInventoryManager? manager = _client.Client.player?.InventoryManager;
        if (manager == null) return EmptyInventorySnapshot;

        HashSet<IInventory> inventories = new(ReferenceEqualityComparer.Instance);
        foreach (IInventory inventory in manager.Inventories.Values) inventories.Add(inventory);
        if (manager.GetHotbarInventory() is { } hotbar) inventories.Add(hotbar);
        if (manager.GetOwnInventory(GlobalConstants.backpackInvClassName) is { } backpack) inventories.Add(backpack);
        if (manager.GetOwnInventory(GlobalConstants.craftingInvClassName) is { } crafting) inventories.Add(crafting);
        foreach (IInventory inventory in manager.OpenedInventories) inventories.Add(inventory);

        Dictionary<string, int> totals = new(StringComparer.Ordinal);
        HashSet<ItemSlot> seenSlots = new(ReferenceEqualityComparer.Instance);
        foreach (IInventory inventory in inventories)
        {
            foreach (ItemSlot? slot in inventory)
            {
                if (slot != null) AddSlot(slot);
            }
        }

        AddSlot(manager.MouseItemSlot);
        return new InventorySnapshot(totals, inventories);

        void AddSlot(ItemSlot slot)
        {
            if (!seenSlots.Add(slot) || slot.Itemstack?.Collectible is not { } collectible) return;
            string code = collectible.Code.ToString();
            totals[code] = totals.GetValueOrDefault(code) + slot.Itemstack.StackSize;
        }
    });

    private static IReadOnlyList<MonkeyInvariant> EffectiveInvariants(MonkeyOptions options)
    {
        List<MonkeyInvariant> invariants = [MonkeyInvariants.ClientJoined, MonkeyInvariants.AllDialogsOnScreen];
        invariants.AddRange(options.Invariants.Where(invariant =>
            invariant.Name != MonkeyInvariants.ClientJoined.Name && invariant.Name != MonkeyInvariants.AllDialogsOnScreen.Name));
        return invariants;
    }

    private static void CheckInvariants(IReadOnlyList<MonkeyInvariant> invariants, MonkeyCheckContext context,
        List<MonkeyViolation> violations)
    {
        foreach (MonkeyInvariant invariant in invariants)
        {
            string? problem;
            try { problem = invariant.Check(context); }
            catch (Exception exception) { problem = $"Invariant threw {exception.GetType().Name}: {exception.Message}"; }
            if (problem != null) violations.Add(new MonkeyViolation(context.Event.Frame, invariant.Name, problem, context.Event));
        }
    }

    private async Task<(string? Path, string? Error)> WriteFailureLogAsync(MonkeyInputLog log, CancellationToken ct)
    {
        string path = Path.Combine(FailureArtifactWriter.Root, "input-monkey", $"seed-{log.Seed}-{Guid.NewGuid():N}.pharosinput");
        try
        {
            await WriteLogAsync(path, log, ct).ConfigureAwait(false);
            return (path, null);
        }
        catch (InvalidDataException exception)
        {
            return (null, exception.Message);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return (null, exception.Message);
        }
    }

    internal static async Task<MonkeyInputLog> ReadLogAsync(string path, CancellationToken ct)
    {
        FileInfo file = new(path);
        if (!file.Exists) throw new FileNotFoundException("Input log was not found.", path);
        if (file.Length > MaximumLogBytes) throw new InvalidDataException($"Input log is larger than {MaximumLogBytes} bytes.");
        await using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read, 32 * 1024, useAsync: true);
        MonkeyInputLog? log = await JsonSerializer.DeserializeAsync<MonkeyInputLog>(stream, s_json, ct).ConfigureAwait(false);
        if (log == null) throw new InvalidDataException("Input log is empty or invalid.");
        ValidateLog(log);
        return log;
    }

    internal static async Task WriteLogAsync(string path, MonkeyInputLog log, CancellationToken ct)
    {
        ValidateLog(log);
        await using BoundedMemoryStream content = new(MaximumLogBytes);
        await JsonSerializer.SerializeAsync(content, log, s_json, ct).ConfigureAwait(false);
        content.Position = 0;

        string fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        string temporaryPath = $"{fullPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            await using (FileStream stream = new(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                32 * 1024, useAsync: true))
            {
                await content.CopyToAsync(stream, 32 * 1024, ct).ConfigureAwait(false);
            }

            File.Move(temporaryPath, fullPath, overwrite: true);
        }
        catch
        {
            try { File.Delete(temporaryPath); }
            catch (IOException) { }
            throw;
        }
    }

    private static JsonSerializerOptions CreateJsonOptions()
    {
        JsonSerializerOptions options = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    internal sealed class SeededRandom
    {
        private ulong _state;

        public SeededRandom(int seed) => _state = (uint)seed ^ 0x9E3779B97F4A7C15UL;

        public int Next(int exclusiveMax) => Next(0, exclusiveMax);

        public int Next(int inclusiveMin, int exclusiveMax)
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(inclusiveMin, exclusiveMax);
            uint range = (uint)(exclusiveMax - inclusiveMin);
            return inclusiveMin + (int)(NextUInt32() % range);
        }

        private uint NextUInt32()
        {
            ulong value = (_state += 0x9E3779B97F4A7C15UL);
            value = (value ^ (value >> 30)) * 0xBF58476D1CE4E5B9UL;
            value = (value ^ (value >> 27)) * 0x94D049BB133111EBUL;
            return (uint)((value ^ (value >> 31)) >> 32);
        }
    }
}
