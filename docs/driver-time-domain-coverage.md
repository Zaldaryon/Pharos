# Driver time-domain coverage

This matrix is generated from public methods declared on driver types and their nested types. PHAROS007 fails the build if a public driver method is missing a declaration; PHAROS006 rejects direct nondeterministic time and random sources; PHAROS008 validates flags and measurement rationales; PHAROS009 requires methods that directly advance ticks or frames to declare `Ticks`.

Coverage: 366 public methods across 72 driver types, including nested public methods.

| Driver | Declared on | Public method | Time domain | Wall-clock rationale |
| --- | --- | --- | --- | --- |
| `Zaldaryon.Pharos.Audio.AmbientSoundDriver` | `Zaldaryon.Pharos.Audio.AmbientSoundDriver` | `System.Boolean IsPlaying(System.String)` | `None` |  |
| `Zaldaryon.Pharos.Audio.AmbientSoundDriver` | `Zaldaryon.Pharos.Audio.AmbientSoundDriver` | `Zaldaryon.Pharos.Audio.AmbientSoundsSnapshot Snapshot()` | `None` |  |
| `Zaldaryon.Pharos.Audio.AudioLevelsDriver` | `Zaldaryon.Pharos.Audio.AudioLevelsDriver` | `Zaldaryon.Pharos.Audio.AudioLevelsSnapshot Snapshot()` | `None` |  |
| `Zaldaryon.Pharos.Audio.MusicDriver` | `Zaldaryon.Pharos.Audio.MusicDriver` | `System.Void Stop()` | `None` |  |
| `Zaldaryon.Pharos.Audio.MusicDriver` | `Zaldaryon.Pharos.Audio.MusicDriver` | `Zaldaryon.Pharos.Audio.MusicSnapshot Snapshot()` | `None` |  |
| `Zaldaryon.Pharos.Core.ClientCommandDriver` | `Zaldaryon.Pharos.Core.ClientCommandDriver` | `System.Boolean Exists(System.String)` | `Ticks` |  |
| `Zaldaryon.Pharos.Core.ClientCommandDriver` | `Zaldaryon.Pharos.Core.ClientCommandDriver` | `System.Collections.Generic.IReadOnlyList<System.String> Names()` | `Ticks` |  |
| `Zaldaryon.Pharos.Core.ClientCommandDriver` | `Zaldaryon.Pharos.Core.ClientCommandDriver` | `System.Threading.Tasks.Task<Zaldaryon.Pharos.Core.ClientCommandResult> ExecuteAsync(System.String, System.Int32, System.Threading.CancellationToken)` | `Ticks` |  |
| `Zaldaryon.Pharos.Core.ClientCommandDriver` | `Zaldaryon.Pharos.Core.ClientCommandDriver` | `System.Threading.Tasks.Task<Zaldaryon.Pharos.Core.ClientCommandResult> ExecuteSuccessAsync(System.String, System.Int32, System.Threading.CancellationToken)` | `Ticks` |  |
| `Zaldaryon.Pharos.Core.ClientCommandDriver` | `Zaldaryon.Pharos.Core.ClientCommandDriver+Run` | `System.Void Start(Vintagestory.Client.NoObf.ClientMain, System.String, System.String)` | `Ticks` |  |
| `Zaldaryon.Pharos.Core.ClientCommandDriver` | `Zaldaryon.Pharos.Core.ClientCommandDriver+Run` | `System.Void Stop(Vintagestory.Client.NoObf.ClientMain)` | `Ticks` |  |
| `Zaldaryon.Pharos.Core.ClientHeldDriver` | `Zaldaryon.Pharos.Core.ClientHeldDriver` | `System.Threading.Tasks.Task<System.Boolean> AttackAsync(System.TimeSpan, System.Int32, System.Threading.CancellationToken)` | `Ticks` |  |
| `Zaldaryon.Pharos.Core.ClientHeldDriver` | `Zaldaryon.Pharos.Core.ClientHeldDriver` | `System.Threading.Tasks.Task<System.Boolean> UseAsync(System.TimeSpan, System.Int32, System.Threading.CancellationToken)` | `Ticks` |  |
| `Zaldaryon.Pharos.Core.ClientHeldDriver` | `Zaldaryon.Pharos.Core.ClientHeldDriver` | `Zaldaryon.Pharos.Items.HeldTraceScope Trace()` | `Ticks` |  |
| `Zaldaryon.Pharos.Core.ClientSettingsDriver` | `Zaldaryon.Pharos.Core.ClientSettingsDriver` | `System.IDisposable Apply(Zaldaryon.Pharos.Core.ClientSettingsProfile)` | `None` |  |
| `Zaldaryon.Pharos.Core.ClientSettingsDriver` | `Zaldaryon.Pharos.Core.ClientSettingsDriver` | `System.Object Get(System.String)` | `None` |  |
| `Zaldaryon.Pharos.Core.ClientSettingsDriver` | `Zaldaryon.Pharos.Core.ClientSettingsDriver` | `System.Threading.Tasks.Task SetAsync(System.String, System.Object, System.Threading.CancellationToken)` | `Ticks` |  |
| `Zaldaryon.Pharos.Core.ClientSettingsDriver` | `Zaldaryon.Pharos.Core.ClientSettingsDriver` | `System.Threading.Tasks.Task<System.IAsyncDisposable> UseColorPresetAsync(System.Int32, System.Threading.CancellationToken)` | `Ticks` |  |
| `Zaldaryon.Pharos.Core.ClientSettingsDriver` | `Zaldaryon.Pharos.Core.ClientSettingsDriver` | `System.Void Set(System.String, System.Object)` | `None` |  |
| `Zaldaryon.Pharos.Core.ClientSettingsDriver` | `Zaldaryon.Pharos.Core.ClientSettingsDriver+AsyncRestore` | `System.Threading.Tasks.ValueTask DisposeAsync()` | `Ticks` |  |
| `Zaldaryon.Pharos.Core.ClientSettingsDriver` | `Zaldaryon.Pharos.Core.ClientSettingsDriver+RestoreHandle` | `System.Void Dispose()` | `None` |  |
| `Zaldaryon.Pharos.Core.ItemDriver` | `Zaldaryon.Pharos.Core.ItemDriver` | `System.Collections.Generic.IReadOnlyDictionary<Zaldaryon.Pharos.Core.IconKey, Zaldaryon.Pharos.Core.FramebufferSnapshot> RenderIcons(System.String, System.Int32, System.Boolean)` | `None` |  |
| `Zaldaryon.Pharos.Core.ItemDriver` | `Zaldaryon.Pharos.Core.ItemDriver` | `System.Int32 SaveIcons(System.String, System.String, System.Int32, System.Boolean)` | `None` |  |
| `Zaldaryon.Pharos.Core.ItemDriver` | `Zaldaryon.Pharos.Core.ItemDriver` | `Vintagestory.API.Common.ItemStack Stack(System.String, System.Int32, System.Nullable<Vintagestory.API.Common.EnumItemClass>)` | `None` |  |
| `Zaldaryon.Pharos.Core.ItemDriver` | `Zaldaryon.Pharos.Core.ItemDriver` | `Zaldaryon.Pharos.Core.FramebufferSnapshot RenderIcon(Vintagestory.API.Common.ItemStack, System.Int32)` | `None` |  |
| `Zaldaryon.Pharos.Core.ItemDriver` | `Zaldaryon.Pharos.Core.ItemDriver` | `Zaldaryon.Pharos.Core.ItemTooltip Tooltip(Vintagestory.API.Common.ItemStack, System.Boolean)` | `None` |  |
| `Zaldaryon.Pharos.Core.ItemDriver` | `Zaldaryon.Pharos.Core.ItemDriver+IconRenderer` | `System.Void Dispose()` | `None` |  |
| `Zaldaryon.Pharos.Core.ItemDriver` | `Zaldaryon.Pharos.Core.ItemDriver+IconRenderer` | `System.Void OnRenderFrame(System.Single, Vintagestory.API.Client.EnumRenderStage)` | `None` |  |
| `Zaldaryon.Pharos.Input.ClipboardDriver` | `Zaldaryon.Pharos.Input.ClipboardDriver` | `System.String Get()` | `None` |  |
| `Zaldaryon.Pharos.Input.ClipboardDriver` | `Zaldaryon.Pharos.Input.ClipboardDriver` | `System.Void Clear()` | `None` |  |
| `Zaldaryon.Pharos.Input.ClipboardDriver` | `Zaldaryon.Pharos.Input.ClipboardDriver` | `System.Void Set(System.String)` | `None` |  |
| `Zaldaryon.Pharos.Input.HotkeyDriver` | `Zaldaryon.Pharos.Input.HotkeyDriver` | `System.Collections.Generic.IReadOnlyList<Zaldaryon.Pharos.Input.HotkeyConflict> Conflicts()` | `Ticks` |  |
| `Zaldaryon.Pharos.Input.HotkeyDriver` | `Zaldaryon.Pharos.Input.HotkeyDriver` | `System.Collections.Generic.IReadOnlyList<Zaldaryon.Pharos.Input.HotkeyInfo> All()` | `Ticks` |  |
| `Zaldaryon.Pharos.Input.HotkeyDriver` | `Zaldaryon.Pharos.Input.HotkeyDriver` | `System.IDisposable Rebind(System.String, Zaldaryon.Pharos.Input.HotkeyBinding)` | `Ticks` |  |
| `Zaldaryon.Pharos.Input.HotkeyDriver` | `Zaldaryon.Pharos.Input.HotkeyDriver` | `System.Threading.Tasks.Task<Zaldaryon.Pharos.Input.HotkeyTriggerResult> PressAsync(System.String, System.Int32, System.Threading.CancellationToken)` | `Ticks` |  |
| `Zaldaryon.Pharos.Input.HotkeyDriver` | `Zaldaryon.Pharos.Input.HotkeyDriver` | `System.Threading.Tasks.Task<Zaldaryon.Pharos.Input.HotkeyTriggerResult> TriggerAsync(System.String, System.Threading.CancellationToken)` | `Ticks` |  |
| `Zaldaryon.Pharos.Input.HotkeyDriver` | `Zaldaryon.Pharos.Input.HotkeyDriver` | `Zaldaryon.Pharos.Input.HotkeyConflict ConflictWith(System.String)` | `Ticks` |  |
| `Zaldaryon.Pharos.Input.HotkeyDriver` | `Zaldaryon.Pharos.Input.HotkeyDriver` | `Zaldaryon.Pharos.Input.HotkeyInfo Get(System.String)` | `Ticks` |  |
| `Zaldaryon.Pharos.Input.HotkeyDriver` | `Zaldaryon.Pharos.Input.HotkeyDriver` | `Zaldaryon.Pharos.Input.HotkeyInfo Require(System.String)` | `Ticks` |  |
| `Zaldaryon.Pharos.Input.HotkeyDriver` | `Zaldaryon.Pharos.Input.HotkeyDriver+Recorder` | `System.Void Dispose()` | `Ticks` |  |
| `Zaldaryon.Pharos.Input.HotkeyDriver` | `Zaldaryon.Pharos.Input.HotkeyDriver+Restore` | `System.Void Dispose()` | `Ticks` |  |
| `Zaldaryon.Pharos.Inspection.AmbientDriver` | `Zaldaryon.Pharos.Inspection.AmbientDriver` | `System.Threading.Tasks.Task<Zaldaryon.Pharos.Inspection.AmbientSnapshot> WaitForBlendAsync(System.Int32, System.Threading.CancellationToken)` | `Ticks` |  |
| `Zaldaryon.Pharos.Inspection.AmbientDriver` | `Zaldaryon.Pharos.Inspection.AmbientDriver` | `Zaldaryon.Pharos.Inspection.AmbientSnapshot Snapshot()` | `None` |  |
| `Zaldaryon.Pharos.Inspection.CameraDriver` | `Zaldaryon.Pharos.Inspection.CameraDriver` | `System.Void LookAt(System.Double, System.Double, System.Double)` | `Ticks` |  |
| `Zaldaryon.Pharos.Inspection.CameraDriver` | `Zaldaryon.Pharos.Inspection.CameraDriver` | `System.Void Rotate(System.Single, System.Single)` | `Ticks` |  |
| `Zaldaryon.Pharos.Inspection.CameraDriver` | `Zaldaryon.Pharos.Inspection.CameraDriver` | `System.Void SetFov(System.Int32)` | `Ticks` |  |
| `Zaldaryon.Pharos.Inspection.CameraDriver` | `Zaldaryon.Pharos.Inspection.CameraDriver` | `System.Void SetMode(Vintagestory.API.Client.EnumCameraMode)` | `Ticks` |  |
| `Zaldaryon.Pharos.Inspection.CameraDriver` | `Zaldaryon.Pharos.Inspection.CameraDriver` | `System.Void SetThirdPersonDistance(System.Single)` | `Ticks` |  |
| `Zaldaryon.Pharos.Inspection.CameraDriver` | `Zaldaryon.Pharos.Inspection.CameraDriver` | `System.Void TogglePerspective()` | `Ticks` |  |
| `Zaldaryon.Pharos.Inspection.CameraDriver` | `Zaldaryon.Pharos.Inspection.CameraDriver` | `Zaldaryon.Pharos.Inspection.CameraSnapshot Snapshot()` | `Ticks` |  |
| `Zaldaryon.Pharos.Inspection.ClientWeatherDriver` | `Zaldaryon.Pharos.Inspection.ClientWeatherDriver` | `System.Void ResetParticleCounters()` | `Ticks` |  |
| `Zaldaryon.Pharos.Inspection.ClientWeatherDriver` | `Zaldaryon.Pharos.Inspection.ClientWeatherDriver` | `Zaldaryon.Pharos.Inspection.WeatherSnapshot Snapshot()` | `Ticks` |  |
| `Zaldaryon.Pharos.Inspection.EntityDriver` | `Zaldaryon.Pharos.Inspection.EntityDriver` | `System.Collections.Generic.IReadOnlyList<Zaldaryon.Pharos.Inspection.AnimationSnapshot> Animations()` | `None` |  |
| `Zaldaryon.Pharos.Inspection.EntityDriver` | `Zaldaryon.Pharos.Inspection.EntityDriver` | `System.Collections.Generic.IReadOnlyList<Zaldaryon.Pharos.Inspection.AnimationSnapshot> Animations(System.Int64)` | `None` |  |
| `Zaldaryon.Pharos.Inspection.EntityDriver` | `Zaldaryon.Pharos.Inspection.EntityDriver` | `Zaldaryon.Pharos.Inspection.EntityShapeSnapshot Shape()` | `None` |  |
| `Zaldaryon.Pharos.Inspection.EntityDriver` | `Zaldaryon.Pharos.Inspection.EntityDriver` | `Zaldaryon.Pharos.Inspection.EntityShapeSnapshot Shape(System.Int64)` | `None` |  |
| `Zaldaryon.Pharos.Inspection.PipelineDriver` | `Zaldaryon.Pharos.Inspection.PipelineDriver` | `System.Collections.Generic.IReadOnlyList<Zaldaryon.Pharos.Inspection.FramebufferInfo> Framebuffers()` | `Ticks` |  |
| `Zaldaryon.Pharos.Inspection.PipelineDriver` | `Zaldaryon.Pharos.Inspection.PipelineDriver` | `System.Collections.Generic.IReadOnlyList<Zaldaryon.Pharos.Inspection.RenderStageInfo> RenderStages()` | `Ticks` |  |
| `Zaldaryon.Pharos.Inspection.PipelineDriver` | `Zaldaryon.Pharos.Inspection.PipelineDriver` | `Zaldaryon.Pharos.Inspection.FramebufferCapture Capture(Vintagestory.API.Client.EnumFrameBuffer, System.Boolean)` | `Ticks` |  |
| `Zaldaryon.Pharos.Inspection.PipelineDriver` | `Zaldaryon.Pharos.Inspection.PipelineDriver` | `Zaldaryon.Pharos.Inspection.FramebufferCapture CaptureScreen(System.Boolean)` | `Ticks` |  |
| `Zaldaryon.Pharos.Inspection.PipelineDriver` | `Zaldaryon.Pharos.Inspection.PipelineDriver` | `Zaldaryon.Pharos.Inspection.FramebufferInfo GetFramebuffer(Vintagestory.API.Client.EnumFrameBuffer)` | `Ticks` |  |
| `Zaldaryon.Pharos.Inspection.ShaderDriver` | `Zaldaryon.Pharos.Inspection.ShaderDriver` | `System.Boolean HasUniform(System.String, System.String)` | `Ticks` |  |
| `Zaldaryon.Pharos.Inspection.ShaderDriver` | `Zaldaryon.Pharos.Inspection.ShaderDriver` | `System.Collections.Generic.IReadOnlyDictionary<System.String, System.Int32> GetUniformLocations(System.String)` | `Ticks` |  |
| `Zaldaryon.Pharos.Inspection.ShaderDriver` | `Zaldaryon.Pharos.Inspection.ShaderDriver` | `System.Collections.Generic.IReadOnlyList<System.String> AllRegisteredShaders()` | `Ticks` |  |
| `Zaldaryon.Pharos.Inspection.ShaderDriver` | `Zaldaryon.Pharos.Inspection.ShaderDriver` | `System.Collections.Generic.IReadOnlyList<Zaldaryon.Pharos.Inspection.ModShaderInfo> ModShaders()` | `Ticks` |  |
| `Zaldaryon.Pharos.Inspection.ShaderDriver` | `Zaldaryon.Pharos.Inspection.ShaderDriver` | `System.Collections.Generic.IReadOnlyList<Zaldaryon.Pharos.Inspection.ShaderProgramInfo> FailedPrograms()` | `Ticks` |  |
| `Zaldaryon.Pharos.Inspection.ShaderDriver` | `Zaldaryon.Pharos.Inspection.ShaderDriver` | `System.Collections.Generic.IReadOnlyList<Zaldaryon.Pharos.Inspection.ShaderProgramInfo> Programs()` | `Ticks` |  |
| `Zaldaryon.Pharos.Inspection.ShaderDriver` | `Zaldaryon.Pharos.Inspection.ShaderDriver` | `Zaldaryon.Pharos.Inspection.ModShaderInfo GetModShader(System.String)` | `Ticks` |  |
| `Zaldaryon.Pharos.Inspection.ShaderDriver` | `Zaldaryon.Pharos.Inspection.ShaderDriver` | `Zaldaryon.Pharos.Inspection.ShaderCompileResult TryRecompile(System.String)` | `Ticks` |  |
| `Zaldaryon.Pharos.Inspection.ShaderDriver` | `Zaldaryon.Pharos.Inspection.ShaderDriver` | `Zaldaryon.Pharos.Inspection.ShaderProgramInfo GetProgram(System.String)` | `Ticks` |  |
| `Zaldaryon.Pharos.Inspection.SkyDriver` | `Zaldaryon.Pharos.Inspection.SkyDriver` | `Zaldaryon.Pharos.Inspection.SkySnapshot Snapshot()` | `Ticks` |  |
| `Zaldaryon.Pharos.Items.GearDriver` | `Zaldaryon.Pharos.Items.GearDriver` | `System.Threading.Tasks.Task<System.Boolean> EquipAsync(System.String, System.String, System.Int32, System.Threading.CancellationToken)` | `Ticks | Calendar` |  |
| `Zaldaryon.Pharos.Items.HeldDriver` | `Zaldaryon.Pharos.Items.HeldDriver` | `Zaldaryon.Pharos.Items.HeldTraceScope Trace()` | `Ticks | Calendar` |  |
| `Zaldaryon.Pharos.Items.ItemDriver` | `Zaldaryon.Pharos.Items.ItemDriver` | `System.Boolean CanMine(Vintagestory.API.Common.ItemStack, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.IPlayer)` | `None` |  |
| `Zaldaryon.Pharos.Items.ItemDriver` | `Zaldaryon.Pharos.Items.ItemDriver` | `System.Collections.Generic.IReadOnlyList<Vintagestory.API.Common.TransitionState> Transitions(Vintagestory.API.Common.ItemSlot)` | `None` |  |
| `Zaldaryon.Pharos.Items.ItemDriver` | `Zaldaryon.Pharos.Items.ItemDriver` | `System.Int32 Durability(System.Int32, Vintagestory.API.Common.IPlayer)` | `None` |  |
| `Zaldaryon.Pharos.Items.ItemDriver` | `Zaldaryon.Pharos.Items.ItemDriver` | `System.Int32 MaxDurability(Vintagestory.API.Common.ItemStack)` | `None` |  |
| `Zaldaryon.Pharos.Items.ItemDriver` | `Zaldaryon.Pharos.Items.ItemDriver` | `System.Int32 RemainingDurability(Vintagestory.API.Common.ItemStack)` | `None` |  |
| `Zaldaryon.Pharos.Items.ItemDriver` | `Zaldaryon.Pharos.Items.ItemDriver` | `System.Int32 ToolTier(Vintagestory.API.Common.ItemStack)` | `None` |  |
| `Zaldaryon.Pharos.Items.ItemDriver` | `Zaldaryon.Pharos.Items.ItemDriver` | `System.Single ContainerTransitionRate(Vintagestory.API.Common.ItemSlot, Vintagestory.API.Common.EnumTransitionType)` | `None` |  |
| `Zaldaryon.Pharos.Items.ItemDriver` | `Zaldaryon.Pharos.Items.ItemDriver` | `System.Single MiningSpeed(Vintagestory.API.Common.ItemStack, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.IPlayer)` | `None` |  |
| `Zaldaryon.Pharos.Items.ItemDriver` | `Zaldaryon.Pharos.Items.ItemDriver` | `System.Single MiningTime(Vintagestory.API.Common.ItemStack, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.IPlayer)` | `None` |  |
| `Zaldaryon.Pharos.Items.ItemDriver` | `Zaldaryon.Pharos.Items.ItemDriver` | `System.Single Temperature(Vintagestory.API.Common.ItemSlot)` | `None` |  |
| `Zaldaryon.Pharos.Items.ItemDriver` | `Zaldaryon.Pharos.Items.ItemDriver` | `System.Single TransitionRate(Vintagestory.API.Common.ItemSlot, Vintagestory.API.Common.EnumTransitionType)` | `None` |  |
| `Zaldaryon.Pharos.Items.ItemDriver` | `Zaldaryon.Pharos.Items.ItemDriver` | `System.Threading.Tasks.Task AgeAsync(System.TimeSpan, System.Int32, System.Threading.CancellationToken)` | `Ticks | Calendar` |  |
| `Zaldaryon.Pharos.Items.ItemDriver` | `Zaldaryon.Pharos.Items.ItemDriver` | `System.Void SetTemperature(Vintagestory.API.Common.ItemSlot, System.Single)` | `None` |  |
| `Zaldaryon.Pharos.Items.ItemDriver` | `Zaldaryon.Pharos.Items.ItemDriver` | `System.Void SetToolMode(System.Int32, System.Int32, Vintagestory.API.Common.IPlayer)` | `None` |  |
| `Zaldaryon.Pharos.Items.ItemDriver` | `Zaldaryon.Pharos.Items.ItemDriver` | `Vintagestory.API.Common.TransitionState Transition(Vintagestory.API.Common.ItemSlot, Vintagestory.API.Common.EnumTransitionType)` | `None` |  |
| `Zaldaryon.Pharos.Items.LiquidDriver` | `Zaldaryon.Pharos.Items.LiquidDriver` | `System.Single Pour(Vintagestory.API.Common.ItemStack, Vintagestory.API.Common.ItemStack, System.Single)` | `Ticks | Calendar` |  |
| `Zaldaryon.Pharos.Items.LiquidDriver` | `Zaldaryon.Pharos.Items.LiquidDriver` | `System.Single Pour(Vintagestory.API.Common.ItemStack, Vintagestory.API.MathTools.BlockPos, System.Single)` | `Ticks | Calendar` |  |
| `Zaldaryon.Pharos.Items.LiquidDriver` | `Zaldaryon.Pharos.Items.LiquidDriver` | `Zaldaryon.Pharos.Items.LiquidContents In(Vintagestory.API.Common.ItemStack)` | `Ticks | Calendar` |  |
| `Zaldaryon.Pharos.Items.LiquidDriver` | `Zaldaryon.Pharos.Items.LiquidDriver` | `Zaldaryon.Pharos.Items.LiquidContents In(Vintagestory.API.MathTools.BlockPos)` | `Ticks | Calendar` |  |
| `Zaldaryon.Pharos.Network.ModNetworkDriver` | `Zaldaryon.Pharos.Network.ModNetworkDriver` | `System.Collections.Generic.IReadOnlyList<T> Received(System.String, System.String)` | `Ticks | Background` |  |
| `Zaldaryon.Pharos.Network.ModNetworkDriver` | `Zaldaryon.Pharos.Network.ModNetworkDriver` | `System.Collections.Generic.IReadOnlyList<T> Sent(System.String, System.String)` | `Ticks | Background` |  |
| `Zaldaryon.Pharos.Network.ModNetworkDriver` | `Zaldaryon.Pharos.Network.ModNetworkDriver` | `System.Collections.Generic.IReadOnlyList<Zaldaryon.Pharos.Network.ModChannelInfo> Channels()` | `Ticks | Background` |  |
| `Zaldaryon.Pharos.Network.ModNetworkDriver` | `Zaldaryon.Pharos.Network.ModNetworkDriver` | `System.Collections.Generic.IReadOnlyList<Zaldaryon.Pharos.Network.ModMessage> Messages(System.String)` | `Ticks | Background` |  |
| `Zaldaryon.Pharos.Network.ModNetworkDriver` | `Zaldaryon.Pharos.Network.ModNetworkDriver` | `System.Collections.Generic.IReadOnlyList<Zaldaryon.Pharos.Network.ModMessage> Of(System.String, Zaldaryon.Pharos.Network.ModMessageDirection, System.String)` | `Ticks | Background` |  |
| `Zaldaryon.Pharos.Network.ModNetworkDriver` | `Zaldaryon.Pharos.Network.ModNetworkDriver` | `System.Int64 Mark()` | `Ticks | Background` |  |
| `Zaldaryon.Pharos.Network.ModNetworkDriver` | `Zaldaryon.Pharos.Network.ModNetworkDriver` | `System.Threading.Tasks.Task<T> WaitForReceivedAsync(System.String, System.Func<T, System.Boolean>, System.Nullable<System.Int64>, System.Int32, System.String, System.Threading.CancellationToken)` | `Ticks | Background` |  |
| `Zaldaryon.Pharos.Network.ModNetworkDriver` | `Zaldaryon.Pharos.Network.ModNetworkDriver` | `System.Threading.Tasks.Task<T> WaitForSentAsync(System.String, System.Func<T, System.Boolean>, System.Nullable<System.Int64>, System.Int32, System.String, System.Threading.CancellationToken)` | `Ticks | Background` |  |
| `Zaldaryon.Pharos.Network.ModNetworkDriver` | `Zaldaryon.Pharos.Network.ModNetworkDriver` | `System.Threading.Tasks.Task<Zaldaryon.Pharos.Network.ModMessage> DeliverAsync(System.String, System.Int32, System.Byte[], System.Threading.CancellationToken)` | `Ticks | Background` |  |
| `Zaldaryon.Pharos.Network.ModNetworkDriver` | `Zaldaryon.Pharos.Network.ModNetworkDriver` | `System.Threading.Tasks.Task<Zaldaryon.Pharos.Network.ModMessage> DeliverAsync(System.String, T, System.String, System.Threading.CancellationToken)` | `Ticks | Background` |  |
| `Zaldaryon.Pharos.Network.ModNetworkDriver` | `Zaldaryon.Pharos.Network.ModNetworkDriver` | `System.Void Clear()` | `Ticks | Background` |  |
| `Zaldaryon.Pharos.Network.ModNetworkDriver` | `Zaldaryon.Pharos.Network.ModNetworkDriver` | `T Decode(Zaldaryon.Pharos.Network.ModMessage)` | `Ticks | Background` |  |
| `Zaldaryon.Pharos.OptimumDriver` | `Zaldaryon.Pharos.OptimumDriver` | `System.Boolean Reset()` | `WallClockMeasurement` | Resets Optimum's process-wide counters to establish a measured baseline. |
| `Zaldaryon.Pharos.OptimumDriver` | `Zaldaryon.Pharos.OptimumDriver` | `System.Double Counter(System.String)` | `WallClockMeasurement` | Reads Optimum's process-wide diagnostic counters. |
| `Zaldaryon.Pharos.OptimumDriver` | `Zaldaryon.Pharos.OptimumDriver` | `System.String Summary()` | `WallClockMeasurement` | Reads Optimum's process-wide diagnostic summaries. |
| `Zaldaryon.Pharos.OptimumDriver` | `Zaldaryon.Pharos.OptimumDriver` | `System.Threading.Tasks.Task<Zaldaryon.Pharos.Core.ClientCommandResult> Command(System.String, System.Int32, System.Threading.CancellationToken)` | `Ticks | WallClockMeasurement` | Runs Optimum's command to read process-wide diagnostic counters across client frames. |
| `Zaldaryon.Pharos.OptimumDriver` | `Zaldaryon.Pharos.OptimumDriver` | `Zaldaryon.Pharos.OptimumWindow Measure()` | `WallClockMeasurement` | Reads Optimum's counters over a measurement window. |
| `Zaldaryon.Pharos.Server.AdminDriver` | `Zaldaryon.Pharos.Server.AdminDriver` | `System.Boolean IsWhitelisted(System.String)` | `None` |  |
| `Zaldaryon.Pharos.Server.AdminDriver` | `Zaldaryon.Pharos.Server.AdminDriver` | `System.Threading.Tasks.Task<Zaldaryon.Pharos.Server.JoinOutcome> TryJoinAsync(System.String, System.Int32, System.Threading.CancellationToken)` | `Ticks` |  |
| `Zaldaryon.Pharos.Server.AdminDriver` | `Zaldaryon.Pharos.Server.AdminDriver` | `System.Void Ban(System.String, System.Nullable<System.DateTime>, System.String)` | `None` |  |
| `Zaldaryon.Pharos.Server.AdminDriver` | `Zaldaryon.Pharos.Server.AdminDriver` | `System.Void Kick(Zaldaryon.Pharos.XUnit.ServerTestPlayer, System.String)` | `None` |  |
| `Zaldaryon.Pharos.Server.AdminDriver` | `Zaldaryon.Pharos.Server.AdminDriver` | `System.Void Unban(System.String)` | `None` |  |
| `Zaldaryon.Pharos.Server.AdminDriver` | `Zaldaryon.Pharos.Server.AdminDriver` | `System.Void Unwhitelist(System.String)` | `None` |  |
| `Zaldaryon.Pharos.Server.AdminDriver` | `Zaldaryon.Pharos.Server.AdminDriver` | `System.Void Whitelist(System.String, System.String)` | `None` |  |
| `Zaldaryon.Pharos.Server.AdminDriver` | `Zaldaryon.Pharos.Server.AdminDriver` | `Zaldaryon.Pharos.Server.BanInfo BanOf(System.String)` | `None` |  |
| `Zaldaryon.Pharos.Server.AnimalDriver` | `Zaldaryon.Pharos.Server.AnimalDriver` | `System.Threading.Tasks.Task<Vintagestory.API.Common.Entities.Entity> GrowAsync(Vintagestory.API.Common.Entities.Entity, System.Double, System.Threading.CancellationToken)` | `Ticks | Calendar | Random | Background` |  |
| `Zaldaryon.Pharos.Server.AnimalDriver` | `Zaldaryon.Pharos.Server.AnimalDriver` | `System.Threading.Tasks.Task<Vintagestory.API.Common.Entities.Entity[]> BreedAsync(Vintagestory.API.Common.Entities.Entity, Vintagestory.API.Common.Entities.Entity, System.Double, System.Threading.CancellationToken)` | `Ticks | Calendar | Random | Background` |  |
| `Zaldaryon.Pharos.Server.AnimalDriver` | `Zaldaryon.Pharos.Server.AnimalDriver` | `System.Void Feed(Vintagestory.API.Common.Entities.Entity, System.Single)` | `Ticks | Calendar | Random | Background` |  |
| `Zaldaryon.Pharos.Server.AnimalDriver` | `Zaldaryon.Pharos.Server.AnimalDriver` | `Zaldaryon.Pharos.Server.AnimalState Of(Vintagestory.API.Common.Entities.Entity)` | `Ticks | Calendar | Random | Background` |  |
| `Zaldaryon.Pharos.Server.AnimalDriver` | `Zaldaryon.Pharos.Server.AnimalDriver` | `Zaldaryon.Pharos.Server.HenBoxState HenBox(Vintagestory.API.MathTools.BlockPos)` | `Ticks | Calendar | Random | Background` |  |
| `Zaldaryon.Pharos.Server.BlockOutcomeDriver` | `Zaldaryon.Pharos.Server.BlockOutcomeDriver` | `System.Boolean BreakDecor(Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockFacing, System.Nullable<System.Int32>)` | `Ticks | Random | Background` |  |
| `Zaldaryon.Pharos.Server.BlockOutcomeDriver` | `Zaldaryon.Pharos.Server.BlockOutcomeDriver` | `System.Boolean CanAcceptFallOnto(Vintagestory.API.MathTools.BlockPos, System.String, Vintagestory.API.Datastructures.TreeAttribute)` | `Ticks | Random | Background` |  |
| `Zaldaryon.Pharos.Server.BlockOutcomeDriver` | `Zaldaryon.Pharos.Server.BlockOutcomeDriver` | `System.Boolean OnFallOnto(Vintagestory.API.MathTools.BlockPos, System.String, Vintagestory.API.Datastructures.TreeAttribute)` | `Ticks | Random | Background` |  |
| `Zaldaryon.Pharos.Server.BlockOutcomeDriver` | `Zaldaryon.Pharos.Server.BlockOutcomeDriver` | `System.Threading.Tasks.Task<System.Collections.Generic.IReadOnlyList<Vintagestory.API.Common.EntityItem>> BreakAndCollectAsync(Zaldaryon.Pharos.XUnit.ServerTestPlayer, Vintagestory.API.MathTools.BlockPos, System.Threading.CancellationToken)` | `Ticks | Random | Background` |  |
| `Zaldaryon.Pharos.Server.BlockOutcomeDriver` | `Zaldaryon.Pharos.Server.BlockOutcomeDriver` | `System.Void Activate(Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Datastructures.ITreeAttribute)` | `Ticks | Random | Background` |  |
| `Zaldaryon.Pharos.Server.BlockOutcomeDriver` | `Zaldaryon.Pharos.Server.BlockOutcomeDriver` | `System.Void Exchange(Vintagestory.API.MathTools.BlockPos, System.String)` | `Ticks | Random | Background` |  |
| `Zaldaryon.Pharos.Server.BlockOutcomeDriver` | `Zaldaryon.Pharos.Server.BlockOutcomeDriver` | `Zaldaryon.Pharos.Server.ContactTrace TraceContacts(Vintagestory.API.MathTools.BlockPos, System.Int32)` | `Ticks | Random | Background` |  |
| `Zaldaryon.Pharos.Server.BlockOutcomeDriver` | `Zaldaryon.Pharos.Server.BlockOutcomeDriver` | `Zaldaryon.Pharos.Server.DropDistribution Drops(Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.ItemStack, System.Int32)` | `Ticks | Random | Background` |  |
| `Zaldaryon.Pharos.Server.BlockOutcomeDriver` | `Zaldaryon.Pharos.Server.BlockOutcomeDriver` | `Zaldaryon.Pharos.Server.NeighbourUpdateTrace TraceNeighbourUpdates(Vintagestory.API.MathTools.BlockPos, System.Int32)` | `Ticks | Random | Background` |  |
| `Zaldaryon.Pharos.Server.BlockTickDriver` | `Zaldaryon.Pharos.Server.BlockTickDriver` | `System.Boolean Tick(Vintagestory.API.MathTools.BlockPos, System.Int32)` | `Ticks | Random | Background` |  |
| `Zaldaryon.Pharos.Server.BlockTickDriver` | `Zaldaryon.Pharos.Server.BlockTickDriver` | `System.Threading.Tasks.Task<System.Int32> TickRegionAsync(Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockPos, System.Int32, System.Int32, System.Threading.CancellationToken)` | `Ticks | Random | Background` |  |
| `Zaldaryon.Pharos.Server.BlockTickDriver` | `Zaldaryon.Pharos.Server.BlockTickDriver` | `System.Void Pause()` | `Ticks` |  |
| `Zaldaryon.Pharos.Server.BlockTickDriver` | `Zaldaryon.Pharos.Server.BlockTickDriver` | `System.Void Resume()` | `Ticks` |  |
| `Zaldaryon.Pharos.Server.BotModNetworkDriver` | `Zaldaryon.Pharos.Server.BotModNetworkDriver` | `System.Threading.Tasks.Task SendAsync(System.String, T, System.String, System.Nullable<System.Boolean>, System.Int32, System.Threading.CancellationToken)` | `Ticks | Background` |  |
| `Zaldaryon.Pharos.Server.BotModNetworkDriver` | `Zaldaryon.Pharos.Server.BotModNetworkDriver` | `System.Void QueueSend(System.String, T, System.String, System.Nullable<System.Boolean>)` | `Ticks | Background` |  |
| `Zaldaryon.Pharos.Server.CalendarDriver` | `Zaldaryon.Pharos.Server.CalendarDriver` | `System.Void Advance(System.TimeSpan)` | `Calendar` |  |
| `Zaldaryon.Pharos.Server.CalendarDriver` | `Zaldaryon.Pharos.Server.CalendarDriver` | `System.Void Freeze()` | `Calendar` |  |
| `Zaldaryon.Pharos.Server.CalendarDriver` | `Zaldaryon.Pharos.Server.CalendarDriver` | `System.Void SetDate(System.Int32, System.Int32, System.Int32)` | `Calendar` |  |
| `Zaldaryon.Pharos.Server.CalendarDriver` | `Zaldaryon.Pharos.Server.CalendarDriver` | `System.Void SetTime(System.Single)` | `Calendar` |  |
| `Zaldaryon.Pharos.Server.CalendarDriver` | `Zaldaryon.Pharos.Server.CalendarDriver` | `System.Void Unfreeze()` | `Calendar` |  |
| `Zaldaryon.Pharos.Server.CalendarDriver` | `Zaldaryon.Pharos.Server.CalendarDriver` | `Vintagestory.API.Common.EnumSeason GetSeason(Vintagestory.API.MathTools.BlockPos)` | `Calendar` |  |
| `Zaldaryon.Pharos.Server.CalendarDriver` | `Zaldaryon.Pharos.Server.CalendarDriver+Internals` | `System.Diagnostics.Stopwatch& Watch(Vintagestory.Common.GameCalendar)` | `Calendar` |  |
| `Zaldaryon.Pharos.Server.CalendarDriver` | `Zaldaryon.Pharos.Server.CalendarDriver+Internals` | `System.Double ProjectedSeconds(Vintagestory.Common.GameCalendar)` | `Calendar | Dt` |  |
| `Zaldaryon.Pharos.Server.CalendarDriver` | `Zaldaryon.Pharos.Server.CalendarDriver+Internals` | `System.Int64& TotalSecondsStart(Vintagestory.Common.GameCalendar)` | `Calendar` |  |
| `Zaldaryon.Pharos.Server.CalendarDriver` | `Zaldaryon.Pharos.Server.CalendarDriver+Internals` | `System.TimeSpan& Timespan(Vintagestory.Common.GameCalendar)` | `Calendar` |  |
| `Zaldaryon.Pharos.Server.ChatDriver` | `Zaldaryon.Pharos.Server.ChatDriver` | `Zaldaryon.Pharos.Server.ChatLog Record()` | `None` |  |
| `Zaldaryon.Pharos.Server.ClimateDriver` | `Zaldaryon.Pharos.Server.ClimateDriver` | `Zaldaryon.Pharos.Server.ClimateOverride Override(Vintagestory.API.MathTools.Cuboidi, System.Nullable<System.Single>, System.Nullable<System.Single>)` | `Calendar | Dt` |  |
| `Zaldaryon.Pharos.Server.ClimateDriver` | `Zaldaryon.Pharos.Server.ClimateDriver` | `Zaldaryon.Pharos.Server.ClimateReading At(Vintagestory.API.MathTools.BlockPos)` | `Calendar | Dt` |  |
| `Zaldaryon.Pharos.Server.ClimateDriver` | `Zaldaryon.Pharos.Server.ClimateDriver+Baseline` | `System.Void Restore()` | `Calendar | Dt` |  |
| `Zaldaryon.Pharos.Server.CommandDriver` | `Zaldaryon.Pharos.Server.CommandDriver` | `System.Collections.Generic.IReadOnlyDictionary<System.String, Zaldaryon.Pharos.Server.CommandNode> Tree(System.String)` | `None` |  |
| `Zaldaryon.Pharos.Server.CommandDriver` | `Zaldaryon.Pharos.Server.CommandDriver` | `System.Threading.Tasks.Task<Zaldaryon.Pharos.Server.ParsedCommand> ParseAsync(System.String, Vintagestory.API.Common.Caller, System.Int32, System.Threading.CancellationToken)` | `Ticks` |  |
| `Zaldaryon.Pharos.Server.CommandDriver` | `Zaldaryon.Pharos.Server.CommandDriver` | `System.Threading.Tasks.Task<Zaldaryon.Pharos.XUnit.CommandResult> ExecuteAsync(System.String, Vintagestory.API.Common.Caller, System.Threading.CancellationToken)` | `Ticks` |  |
| `Zaldaryon.Pharos.Server.CommandDriver` | `Zaldaryon.Pharos.Server.CommandDriver` | `Vintagestory.API.Common.Caller ConsoleCaller()` | `None` |  |
| `Zaldaryon.Pharos.Server.CommandDriver` | `Zaldaryon.Pharos.Server.CommandDriver` | `Vintagestory.API.Common.Caller EntityCaller(Vintagestory.API.Common.Entities.Entity)` | `None` |  |
| `Zaldaryon.Pharos.Server.CommandDriver` | `Zaldaryon.Pharos.Server.CommandDriver` | `Vintagestory.API.Common.Caller PlayerCaller(Vintagestory.API.Server.IServerPlayer)` | `None` |  |
| `Zaldaryon.Pharos.Server.CommandDriver` | `Zaldaryon.Pharos.Server.CommandDriver` | `Vintagestory.API.Common.Caller PositionCaller(Vintagestory.API.MathTools.Vec3d)` | `None` |  |
| `Zaldaryon.Pharos.Server.CommandDriver` | `Zaldaryon.Pharos.Server.CommandDriver` | `Zaldaryon.Pharos.Server.CommandNode Node(System.String)` | `None` |  |
| `Zaldaryon.Pharos.Server.CommandDriver` | `Zaldaryon.Pharos.Server.CommandDriver+ParseOutcome` | `Zaldaryon.Pharos.Server.CommandDriver+ParseOutcome Failed(System.Collections.Generic.IReadOnlyList<System.String>, System.String)` | `None` |  |
| `Zaldaryon.Pharos.Server.CommandDriver` | `Zaldaryon.Pharos.Server.CommandDriver+ParseOutcome` | `Zaldaryon.Pharos.Server.ParsedCommand Complete()` | `None` |  |
| `Zaldaryon.Pharos.Server.DialogueDriver` | `Zaldaryon.Pharos.Server.DialogueDriver` | `System.Threading.Tasks.Task<Zaldaryon.Pharos.Server.DialogueLines> ChooseAsync(System.Int32, System.Threading.CancellationToken)` | `None` |  |
| `Zaldaryon.Pharos.Server.DialogueDriver` | `Zaldaryon.Pharos.Server.DialogueDriver` | `System.Threading.Tasks.Task<Zaldaryon.Pharos.Server.DialogueLines> StartAsync(Zaldaryon.Pharos.XUnit.ServerTestPlayer, Vintagestory.API.Common.Entities.Entity, System.Threading.CancellationToken)` | `None` |  |
| `Zaldaryon.Pharos.Server.FarmingDriver` | `Zaldaryon.Pharos.Server.FarmingDriver` | `System.Boolean Fertilize(Zaldaryon.Pharos.XUnit.ServerTestPlayer, Vintagestory.API.MathTools.BlockPos, System.String)` | `Ticks | Calendar` |  |
| `Zaldaryon.Pharos.Server.FarmingDriver` | `Zaldaryon.Pharos.Server.FarmingDriver` | `System.Threading.Tasks.Task PlayAsync(System.Collections.Generic.IEnumerable<Vintagestory.API.MathTools.BlockPos>, System.TimeSpan, System.Threading.CancellationToken)` | `Ticks | Calendar` |  |
| `Zaldaryon.Pharos.Server.FarmingDriver` | `Zaldaryon.Pharos.Server.FarmingDriver` | `System.Threading.Tasks.Task<System.Boolean> PlantAsync(Zaldaryon.Pharos.XUnit.ServerTestPlayer, Vintagestory.API.MathTools.BlockPos, System.String)` | `Ticks | Calendar` |  |
| `Zaldaryon.Pharos.Server.FarmingDriver` | `Zaldaryon.Pharos.Server.FarmingDriver` | `System.Threading.Tasks.Task<System.ValueTuple<System.Int32, System.Double>> GrowAsync(Vintagestory.API.MathTools.BlockPos, System.Int32, System.Double, System.Threading.CancellationToken)` | `Ticks | Calendar` |  |
| `Zaldaryon.Pharos.Server.FarmingDriver` | `Zaldaryon.Pharos.Server.FarmingDriver` | `System.Void PlaceField(Vintagestory.API.MathTools.BlockPos, System.String)` | `Ticks | Calendar` |  |
| `Zaldaryon.Pharos.Server.FarmingDriver` | `Zaldaryon.Pharos.Server.FarmingDriver` | `Zaldaryon.Pharos.Server.FarmlandReading Farmland(Vintagestory.API.MathTools.BlockPos)` | `Ticks | Calendar` |  |
| `Zaldaryon.Pharos.Server.FireDriver` | `Zaldaryon.Pharos.Server.FireDriver` | `System.Threading.Tasks.Task SpreadAsync(System.Int32, System.Threading.CancellationToken)` | `Ticks | Calendar` |  |
| `Zaldaryon.Pharos.Server.FireDriver` | `Zaldaryon.Pharos.Server.FireDriver` | `System.Void Ignite(Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockFacing)` | `Ticks | Calendar` |  |
| `Zaldaryon.Pharos.Server.FireDriver` | `Zaldaryon.Pharos.Server.FireDriver` | `Zaldaryon.Pharos.Server.FireState State(Vintagestory.API.MathTools.BlockPos)` | `Ticks | Calendar` |  |
| `Zaldaryon.Pharos.Server.GroupDriver` | `Zaldaryon.Pharos.Server.GroupDriver` | `Vintagestory.API.Common.EnumPlayerGroupMemberShip Membership(Zaldaryon.Pharos.XUnit.ServerTestPlayer, Vintagestory.API.Server.PlayerGroup)` | `None` |  |
| `Zaldaryon.Pharos.Server.GroupDriver` | `Zaldaryon.Pharos.Server.GroupDriver` | `Vintagestory.API.Server.PlayerGroup Create(System.String, Zaldaryon.Pharos.XUnit.ServerTestPlayer, Zaldaryon.Pharos.XUnit.ServerTestPlayer[])` | `Calendar` |  |
| `Zaldaryon.Pharos.Server.GroupDriver` | `Zaldaryon.Pharos.Server.GroupDriver` | `Vintagestory.API.Server.PlayerGroup Find(System.String)` | `None` |  |
| `Zaldaryon.Pharos.Server.GroupDriver` | `Zaldaryon.Pharos.Server.GroupDriver+Baseline` | `System.Void Restore()` | `None` |  |
| `Zaldaryon.Pharos.Server.InventoryDriver` | `Zaldaryon.Pharos.Server.InventoryDriver` | `System.Boolean HasInventory(Vintagestory.API.MathTools.BlockPos)` | `None` |  |
| `Zaldaryon.Pharos.Server.InventoryDriver` | `Zaldaryon.Pharos.Server.InventoryDriver` | `System.Threading.Tasks.Task<Zaldaryon.Pharos.Server.ItemFlowReport> RunFlowAsync(Vintagestory.API.MathTools.BlockPos, System.Int32, System.Int32, System.Threading.CancellationToken)` | `Ticks` |  |
| `Zaldaryon.Pharos.Server.InventoryDriver` | `Zaldaryon.Pharos.Server.InventoryDriver` | `Zaldaryon.Pharos.Items.BagContents Bag(Vintagestory.API.Common.ItemSlot)` | `None` |  |
| `Zaldaryon.Pharos.Server.InventoryDriver` | `Zaldaryon.Pharos.Server.InventoryDriver` | `Zaldaryon.Pharos.Server.ContainerInventory At(Vintagestory.API.MathTools.BlockPos)` | `None` |  |
| `Zaldaryon.Pharos.Server.InventoryDriver` | `Zaldaryon.Pharos.Server.InventoryDriver` | `Zaldaryon.Pharos.Server.ContainerInventory GroundStorage(Vintagestory.API.MathTools.BlockPos)` | `None` |  |
| `Zaldaryon.Pharos.Server.InventoryDriver` | `Zaldaryon.Pharos.Server.InventoryDriver` | `Zaldaryon.Pharos.Server.ItemTotals Totals(Vintagestory.API.MathTools.BlockPos, System.Int32)` | `None` |  |
| `Zaldaryon.Pharos.Server.LandClaimDriver` | `Zaldaryon.Pharos.Server.LandClaimDriver` | `System.Boolean Remove(Vintagestory.API.Common.LandClaim)` | `None` |  |
| `Zaldaryon.Pharos.Server.LandClaimDriver` | `Zaldaryon.Pharos.Server.LandClaimDriver` | `Vintagestory.API.Common.LandClaim Add(Zaldaryon.Pharos.XUnit.ServerTestPlayer, Vintagestory.API.MathTools.Cuboidi)` | `None` |  |
| `Zaldaryon.Pharos.Server.LandClaimDriver` | `Zaldaryon.Pharos.Server.LandClaimDriver` | `Vintagestory.API.Common.LandClaim[] At(Vintagestory.API.MathTools.BlockPos)` | `None` |  |
| `Zaldaryon.Pharos.Server.LandClaimDriver` | `Zaldaryon.Pharos.Server.LandClaimDriver+LandClaimBaseline` | `System.Int32 Restore()` | `None` |  |
| `Zaldaryon.Pharos.Server.ModConfigDriver` | `Zaldaryon.Pharos.Server.ModConfigDriver` | `System.Void Write(System.String, T)` | `None` |  |
| `Zaldaryon.Pharos.Server.PlayerDataDriver` | `Zaldaryon.Pharos.Server.PlayerDataDriver` | `Vintagestory.API.Server.IServerPlayerData Of(System.String)` | `None` |  |
| `Zaldaryon.Pharos.Server.PlayerDataDriver` | `Zaldaryon.Pharos.Server.PlayerDataDriver` | `Vintagestory.API.Server.IServerPlayerData Of(Zaldaryon.Pharos.XUnit.ServerTestPlayer)` | `None` |  |
| `Zaldaryon.Pharos.Server.ProcessingDriver` | `Zaldaryon.Pharos.Server.ProcessingDriver` | `Zaldaryon.Pharos.Server.BarrelFacade Barrel(Vintagestory.API.MathTools.BlockPos)` | `Ticks | Calendar | Random | Background` |  |
| `Zaldaryon.Pharos.Server.ProcessingDriver` | `Zaldaryon.Pharos.Server.ProcessingDriver` | `Zaldaryon.Pharos.Server.FirepitFacade Firepit(Vintagestory.API.MathTools.BlockPos)` | `Ticks | Calendar | Random | Background` |  |
| `Zaldaryon.Pharos.Server.ProcessingDriver` | `Zaldaryon.Pharos.Server.ProcessingDriver` | `Zaldaryon.Pharos.Server.OvenFacade Oven(Vintagestory.API.MathTools.BlockPos)` | `Ticks | Calendar | Random | Background` |  |
| `Zaldaryon.Pharos.Server.ProcessingDriver` | `Zaldaryon.Pharos.Server.ProcessingDriver` | `Zaldaryon.Pharos.Server.QuernFacade Quern(Vintagestory.API.MathTools.BlockPos)` | `Ticks | Calendar | Random | Background` |  |
| `Zaldaryon.Pharos.Server.ProjectileDriver` | `Zaldaryon.Pharos.Server.ProjectileDriver` | `System.Threading.Tasks.Task<Zaldaryon.Pharos.Server.ProjectileHit> WaitForImpactAsync(Zaldaryon.Pharos.Server.ProjectileRecord, System.Int32, System.Threading.CancellationToken)` | `Ticks | Random | Background` |  |
| `Zaldaryon.Pharos.Server.ProjectileDriver` | `Zaldaryon.Pharos.Server.ProjectileDriver` | `System.Threading.Tasks.Task<Zaldaryon.Pharos.Server.ProjectileRecord> FireAsync(Zaldaryon.Pharos.XUnit.ServerTestPlayer, System.Int32, Vintagestory.API.MathTools.Vec3d, System.Single, System.Threading.CancellationToken)` | `Ticks | Random | Background` |  |
| `Zaldaryon.Pharos.Server.ProjectileDriver` | `Zaldaryon.Pharos.Server.ProjectileDriver` | `Zaldaryon.Pharos.Server.ProjectileLog Track(Vintagestory.API.MathTools.BlockPos, System.Int32)` | `Ticks | Random | Background` |  |
| `Zaldaryon.Pharos.Server.PvpDriver` | `Zaldaryon.Pharos.Server.PvpDriver+Baseline` | `System.Void Restore()` | `None` |  |
| `Zaldaryon.Pharos.Server.RecipeDriver` | `Zaldaryon.Pharos.Server.RecipeDriver` | `System.Collections.Generic.IReadOnlyList<Zaldaryon.Pharos.Server.UnresolvedRecipe> Unresolved(System.String)` | `None` |  |
| `Zaldaryon.Pharos.Server.RecipeDriver` | `Zaldaryon.Pharos.Server.RecipeDriver` | `System.Threading.Tasks.Task CompleteVoxelRecipeAsync(Zaldaryon.Pharos.XUnit.ServerTestPlayer, Vintagestory.API.MathTools.BlockPos, System.String, System.Int32)` | `None` |  |
| `Zaldaryon.Pharos.Server.RecipeDriver` | `Zaldaryon.Pharos.Server.RecipeDriver` | `System.Threading.Tasks.Task<Zaldaryon.Pharos.Server.GridMatch> MatchAsync(System.String[], System.Threading.CancellationToken)` | `None` |  |
| `Zaldaryon.Pharos.Server.RecipeDriver` | `Zaldaryon.Pharos.Server.RecipeDriver` | `System.Threading.Tasks.Task<Zaldaryon.Pharos.Server.GridMatch> MatchAsync(Vintagestory.API.Common.ItemStack[], System.Threading.CancellationToken)` | `None` |  |
| `Zaldaryon.Pharos.Server.RecipeDriver` | `Zaldaryon.Pharos.Server.RecipeDriver` | `System.Void PlaceClayForm(Vintagestory.API.MathTools.BlockPos, System.String)` | `None` |  |
| `Zaldaryon.Pharos.Server.RecipeDriver` | `Zaldaryon.Pharos.Server.RecipeDriver` | `System.Void PlaceKnappingSurface(Vintagestory.API.MathTools.BlockPos, System.String)` | `None` |  |
| `Zaldaryon.Pharos.Server.RecipeDriver` | `Zaldaryon.Pharos.Server.RecipeDriver` | `Zaldaryon.Pharos.Server.GridMatch Match(Zaldaryon.Pharos.XUnit.ServerTestPlayer, System.String[])` | `None` |  |
| `Zaldaryon.Pharos.Server.RecipeDriver` | `Zaldaryon.Pharos.Server.RecipeDriver` | `Zaldaryon.Pharos.Server.GridMatch Match(Zaldaryon.Pharos.XUnit.ServerTestPlayer, Vintagestory.API.Common.ItemStack[])` | `None` |  |
| `Zaldaryon.Pharos.Server.RegionSnapshotDriver` | `Zaldaryon.Pharos.Server.RegionSnapshotDriver` | `System.String Region(Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockPos)` | `None` |  |
| `Zaldaryon.Pharos.Server.ReinforcementDriver` | `Zaldaryon.Pharos.Server.ReinforcementDriver` | `System.Boolean Reinforce(Vintagestory.API.MathTools.BlockPos, System.Int32, Zaldaryon.Pharos.XUnit.ServerTestPlayer)` | `None` |  |
| `Zaldaryon.Pharos.Server.ReinforcementDriver` | `Zaldaryon.Pharos.Server.ReinforcementDriver` | `System.Nullable<System.Int32> Strength(Vintagestory.API.MathTools.BlockPos)` | `None` |  |
| `Zaldaryon.Pharos.Server.ReinforcementDriver` | `Zaldaryon.Pharos.Server.ReinforcementDriver+Baseline` | `System.Void Restore()` | `None` |  |
| `Zaldaryon.Pharos.Server.RoleDriver` | `Zaldaryon.Pharos.Server.RoleDriver` | `System.String Assign(Zaldaryon.Pharos.XUnit.ServerTestPlayer, System.String)` | `Ticks` |  |
| `Zaldaryon.Pharos.Server.ServerConfigDriver` | `Zaldaryon.Pharos.Server.ServerConfigDriver` | `System.Void Set(System.Action<Vintagestory.Server.ServerConfig>)` | `None` |  |
| `Zaldaryon.Pharos.Server.ServerEntityDriver` | `Zaldaryon.Pharos.Server.ServerEntityDriver` | `System.Collections.Generic.IReadOnlyList<System.String> ActiveTasks(Vintagestory.API.Common.Entities.Entity)` | `Ticks | Random | Background` |  |
| `Zaldaryon.Pharos.Server.ServerEntityDriver` | `Zaldaryon.Pharos.Server.ServerEntityDriver` | `System.Threading.Tasks.Task WaitUntilAtAsync(Vintagestory.API.Common.Entities.Entity, Vintagestory.API.MathTools.Vec3d, System.Double, System.Int32, System.Threading.CancellationToken)` | `Ticks | Random | Background` |  |
| `Zaldaryon.Pharos.Server.ServerEntityDriver` | `Zaldaryon.Pharos.Server.ServerEntityDriver` | `System.Threading.Tasks.Task<Vintagestory.API.Common.Entities.Entity> SpawnAndKeepOnlyTaskAsync(System.String, System.String, Vintagestory.API.MathTools.Vec3d, System.Action<Vintagestory.API.Common.Entities.Entity>)` | `Ticks | Random | Background` |  |
| `Zaldaryon.Pharos.Server.ServerEntityDriver` | `Zaldaryon.Pharos.Server.ServerEntityDriver` | `System.Threading.Tasks.Task<Vintagestory.API.Common.Entities.Entity> SpawnAsync(System.String, Vintagestory.API.MathTools.BlockPos, System.Action<Vintagestory.API.Common.Entities.Entity>)` | `Ticks | Random | Background` |  |
| `Zaldaryon.Pharos.Server.ServerEntityDriver` | `Zaldaryon.Pharos.Server.ServerEntityDriver` | `System.Threading.Tasks.Task<Vintagestory.API.Common.Entities.Entity> SpawnAsync(System.String, Vintagestory.API.MathTools.Vec3d, System.Action<Vintagestory.API.Common.Entities.Entity>)` | `Ticks | Random | Background` |  |
| `Zaldaryon.Pharos.Server.ServerEntityDriver` | `Zaldaryon.Pharos.Server.ServerEntityDriver` | `System.Threading.Tasks.Task<Vintagestory.API.Common.Entities.Entity> SpawnWithOnlyTaskAsync(System.String, Vintagestory.API.Datastructures.JsonObject, Vintagestory.API.MathTools.Vec3d, System.Action<Vintagestory.API.Common.Entities.Entity>)` | `Ticks | Random | Background` |  |
| `Zaldaryon.Pharos.Server.ServerEntityDriver` | `Zaldaryon.Pharos.Server.ServerEntityDriver` | `System.Threading.Tasks.Task<Zaldaryon.Pharos.Events.EntityDespawned> WaitForDespawnAsync(Vintagestory.API.Common.Entities.Entity, System.Int32, System.Threading.CancellationToken)` | `Ticks | Random | Background` |  |
| `Zaldaryon.Pharos.Server.ServerEntityDriver` | `Zaldaryon.Pharos.Server.ServerEntityDriver` | `System.Threading.Tasks.Task<Zaldaryon.Pharos.Events.EntityDied> WaitForDeathAsync(Vintagestory.API.Common.Entities.Entity, System.Int32, System.Threading.CancellationToken)` | `Ticks | Random | Background` |  |
| `Zaldaryon.Pharos.Server.ServerEntityDriver` | `Zaldaryon.Pharos.Server.ServerEntityDriver` | `System.Threading.Tasks.Task<Zaldaryon.Pharos.Server.PathfindResult> PathfindAsync(Vintagestory.API.MathTools.Vec3d, Vintagestory.API.MathTools.Vec3d, System.String, System.Int32, System.Threading.CancellationToken)` | `Ticks | Random | Background` |  |
| `Zaldaryon.Pharos.Server.ServerEntityDriver` | `Zaldaryon.Pharos.Server.ServerEntityDriver` | `System.Void Ignite(Vintagestory.API.Common.Entities.Entity)` | `Ticks | Random | Background` |  |
| `Zaldaryon.Pharos.Server.ServerEntityDriver` | `Zaldaryon.Pharos.Server.ServerEntityDriver` | `System.Void InLiquid(Vintagestory.API.Common.Entities.Entity, System.Boolean, System.Boolean)` | `Ticks | Random | Background` |  |
| `Zaldaryon.Pharos.Server.ServerEntityDriver` | `Zaldaryon.Pharos.Server.ServerEntityDriver` | `System.Void Notify(Vintagestory.API.Common.Entities.Entity, System.String, System.Object)` | `Ticks | Random | Background` |  |
| `Zaldaryon.Pharos.Server.ServerEntityDriver` | `Zaldaryon.Pharos.Server.ServerEntityDriver` | `System.Void StartTask(Vintagestory.API.Common.Entities.Entity, System.String)` | `Ticks | Random | Background` |  |
| `Zaldaryon.Pharos.Server.ServerEntityDriver` | `Zaldaryon.Pharos.Server.ServerEntityDriver` | `System.Void StopTask(Vintagestory.API.Common.Entities.Entity, System.String)` | `Ticks | Random | Background` |  |
| `Zaldaryon.Pharos.Server.ServerEntityDriver` | `Zaldaryon.Pharos.Server.ServerEntityDriver` | `Zaldaryon.Pharos.Server.SpawnCheck CanSpawnAt(System.String, Vintagestory.API.MathTools.BlockPos)` | `Ticks | Random | Background` |  |
| `Zaldaryon.Pharos.Server.ServerModNetworkDriver` | `Zaldaryon.Pharos.Server.ServerModNetworkDriver` | `System.Collections.Generic.IReadOnlyList<Zaldaryon.Pharos.Network.ModChannelInfo> Channels()` | `Ticks | Background` |  |
| `Zaldaryon.Pharos.Server.ServerModNetworkDriver` | `Zaldaryon.Pharos.Server.ServerModNetworkDriver` | `System.Collections.Generic.IReadOnlyList<Zaldaryon.Pharos.Server.ServerModMessage> Messages()` | `Ticks | Background` |  |
| `Zaldaryon.Pharos.Server.ServerModNetworkDriver` | `Zaldaryon.Pharos.Server.ServerModNetworkDriver` | `System.Void Clear()` | `Ticks | Background` |  |
| `Zaldaryon.Pharos.Server.ServerModNetworkDriver` | `Zaldaryon.Pharos.Server.ServerModNetworkDriver` | `Zaldaryon.Pharos.Server.ServerModMessageLog Record(System.String, System.Int32)` | `Ticks | Background` |  |
| `Zaldaryon.Pharos.Server.ServerProfileDriver` | `Zaldaryon.Pharos.Server.ServerProfileDriver` | `System.Threading.Tasks.Task<Zaldaryon.Pharos.Server.ServerProfile> MeasureAsync(System.Int32, System.Threading.CancellationToken)` | `Ticks | WallClockMeasurement` | Measures elapsed CPU time while driving server ticks. |
| `Zaldaryon.Pharos.Server.ServerProfileDriver` | `Zaldaryon.Pharos.Server.ServerProfileDriver` | `Zaldaryon.Pharos.Server.ServerProfile Measure(System.Int32)` | `Ticks | WallClockMeasurement` | Measures elapsed CPU time while driving server ticks. |
| `Zaldaryon.Pharos.Server.ServerSavesDriver` | `Zaldaryon.Pharos.Server.ServerSavesDriver` | `System.Threading.Tasks.Task<Zaldaryon.Pharos.Server.SaveProfile> MeasureAsync(System.Threading.CancellationToken)` | `WallClockMeasurement` | Measures total and per-category save duration using Stopwatch. |
| `Zaldaryon.Pharos.Server.ServerSavesDriver` | `Zaldaryon.Pharos.Server.ServerSavesDriver` | `Zaldaryon.Pharos.Server.SaveProfile Measure(System.Threading.CancellationToken)` | `WallClockMeasurement` | Measures total and per-category save duration using Stopwatch. |
| `Zaldaryon.Pharos.Server.ServerWorldgenDriver` | `Zaldaryon.Pharos.Server.ServerWorldgenDriver` | `System.Boolean TryPlaceBlockForWorldGen(System.String, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockFacing, System.Int64, Vintagestory.API.Common.BlockPatchAttributes)` | `Ticks | Random | Background` |  |
| `Zaldaryon.Pharos.Server.ServerWorldgenDriver` | `Zaldaryon.Pharos.Server.ServerWorldgenDriver` | `System.Boolean TryPlaceBlockForWorldGenUnderwater(System.String, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockFacing, System.Int32, System.Int32, System.Int64, Vintagestory.API.Common.BlockPatchAttributes)` | `Ticks | Random | Background` |  |
| `Zaldaryon.Pharos.Server.ServerWorldgenDriver` | `Zaldaryon.Pharos.Server.ServerWorldgenDriver` | `System.Threading.Tasks.Task<Zaldaryon.Pharos.Server.WorldgenProfile> MeasureAsync(System.Int32, System.Int32, System.Int32, System.Int32, System.Int32, System.Threading.CancellationToken)` | `Ticks | Random | Background | WallClockMeasurement` | Returns Stopwatch-based timings for world-generation work while driving server ticks. |
| `Zaldaryon.Pharos.Server.ServerWorldgenDriver` | `Zaldaryon.Pharos.Server.ServerWorldgenDriver` | `Zaldaryon.Pharos.Server.WorldgenProfile Measure(System.Int32, System.Int32, System.Int32, System.Int32, System.Int32)` | `Ticks | Random | Background | WallClockMeasurement` | Returns Stopwatch-based timings for world-generation work while driving server ticks. |
| `Zaldaryon.Pharos.Server.SnowDriver` | `Zaldaryon.Pharos.Server.SnowDriver` | `System.Boolean AllowsSnow(Vintagestory.API.MathTools.BlockPos)` | `Ticks | Calendar` |  |
| `Zaldaryon.Pharos.Server.SnowDriver` | `Zaldaryon.Pharos.Server.SnowDriver` | `System.Single LevelAt(Vintagestory.API.MathTools.BlockPos)` | `Ticks | Calendar` |  |
| `Zaldaryon.Pharos.Server.SnowDriver` | `Zaldaryon.Pharos.Server.SnowDriver` | `System.Threading.Tasks.Task<System.Boolean> UpdateAsync(Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockPos, System.Int32, System.Threading.CancellationToken)` | `Ticks | Calendar` |  |
| `Zaldaryon.Pharos.Server.SnowDriver` | `Zaldaryon.Pharos.Server.SnowDriver` | `System.Void PerformSnowLevelUpdate(Vintagestory.API.MathTools.BlockPos, System.String, System.Single)` | `Ticks | Calendar` |  |
| `Zaldaryon.Pharos.Server.SnowDriver` | `Zaldaryon.Pharos.Server.SnowDriver` | `Vintagestory.API.Common.Block SnowCoveredVariantAt(Vintagestory.API.MathTools.BlockPos, System.Single)` | `Ticks | Calendar` |  |
| `Zaldaryon.Pharos.Server.SnowDriver` | `Zaldaryon.Pharos.Server.SnowDriver+Member` | `System.Object Call(System.Object, System.String, System.Object[])` | `Ticks | Calendar` |  |
| `Zaldaryon.Pharos.Server.SnowDriver` | `Zaldaryon.Pharos.Server.SnowDriver+Member` | `System.Object Get(System.Object, System.String)` | `Ticks | Calendar` |  |
| `Zaldaryon.Pharos.Server.TemporalDriver` | `Zaldaryon.Pharos.Server.TemporalDriver` | `System.Boolean SetWard(Vintagestory.API.MathTools.BlockPos, System.Boolean)` | `Ticks | Calendar | Random | Background` |  |
| `Zaldaryon.Pharos.Server.TemporalDriver` | `Zaldaryon.Pharos.Server.TemporalDriver` | `System.Single StabilityAt(Vintagestory.API.MathTools.BlockPos)` | `Ticks | Calendar | Random | Background` |  |
| `Zaldaryon.Pharos.Server.TemporalDriver` | `Zaldaryon.Pharos.Server.TemporalDriver` | `System.Threading.Tasks.Task EndStormAsync(System.Threading.CancellationToken)` | `Ticks | Calendar | Random | Background` |  |
| `Zaldaryon.Pharos.Server.TemporalDriver` | `Zaldaryon.Pharos.Server.TemporalDriver` | `System.Threading.Tasks.Task StartStormAsync(Zaldaryon.Pharos.Server.TemporalStormStrength, System.Threading.CancellationToken)` | `Ticks | Calendar | Random | Background` |  |
| `Zaldaryon.Pharos.Server.TemporalDriver` | `Zaldaryon.Pharos.Server.TemporalDriver` | `System.Threading.Tasks.Task<Zaldaryon.Pharos.XUnit.BotResult> UseGearAsync(Zaldaryon.Pharos.XUnit.ServerTestPlayer, System.Int32, System.Int32, Vintagestory.API.MathTools.BlockPos, System.Threading.CancellationToken)` | `Ticks | Calendar | Random | Background` |  |
| `Zaldaryon.Pharos.Server.TemporalDriver` | `Zaldaryon.Pharos.Server.TemporalDriver` | `System.Void ClearRifts()` | `Ticks | Calendar | Random | Background` |  |
| `Zaldaryon.Pharos.Server.TemporalDriver` | `Zaldaryon.Pharos.Server.TemporalDriver` | `Zaldaryon.Pharos.Server.TemporalRift SpawnRift(Vintagestory.API.MathTools.BlockPos, System.Double)` | `Ticks | Calendar | Random | Background` |  |
| `Zaldaryon.Pharos.Server.TemporalDriver` | `Zaldaryon.Pharos.Server.TemporalDriver` | `Zaldaryon.Pharos.Server.TemporalWard Ward(Vintagestory.API.MathTools.BlockPos)` | `Ticks | Calendar | Random | Background` |  |
| `Zaldaryon.Pharos.Server.TradeDriver` | `Zaldaryon.Pharos.Server.TradeDriver` | `System.Threading.Tasks.Task RestockAsync(Vintagestory.API.Common.Entities.Entity, System.Threading.CancellationToken)` | `Ticks | Calendar` |  |
| `Zaldaryon.Pharos.Server.TradeDriver` | `Zaldaryon.Pharos.Server.TradeDriver` | `System.Threading.Tasks.Task<Zaldaryon.Pharos.Server.TradeResult> TradeAsync(Zaldaryon.Pharos.XUnit.ServerTestPlayer, Vintagestory.API.Common.Entities.Entity, System.Collections.Generic.IReadOnlyList<System.String>, System.Collections.Generic.IReadOnlyList<System.String>, System.Threading.CancellationToken)` | `Ticks | Calendar` |  |
| `Zaldaryon.Pharos.Server.TradeDriver` | `Zaldaryon.Pharos.Server.TradeDriver` | `Zaldaryon.Pharos.Server.TraderView Of(Vintagestory.API.Common.Entities.Entity, Zaldaryon.Pharos.XUnit.ServerTestPlayer)` | `Ticks | Calendar` |  |
| `Zaldaryon.Pharos.Server.WeatherDriver` | `Zaldaryon.Pharos.Server.WeatherDriver` | `System.Double WindSpeedAt(Vintagestory.API.MathTools.Vec3d)` | `Ticks | Calendar | Random | Background` |  |
| `Zaldaryon.Pharos.Server.WeatherDriver` | `Zaldaryon.Pharos.Server.WeatherDriver` | `System.String PatternAt(Vintagestory.API.MathTools.BlockPos)` | `Ticks | Calendar | Random | Background` |  |
| `Zaldaryon.Pharos.Server.WeatherDriver` | `Zaldaryon.Pharos.Server.WeatherDriver` | `System.Void ResumeChanges()` | `Ticks | Calendar | Random | Background` |  |
| `Zaldaryon.Pharos.Server.WeatherDriver` | `Zaldaryon.Pharos.Server.WeatherDriver` | `System.Void SetPattern(System.String, Vintagestory.API.MathTools.BlockPos)` | `Ticks | Calendar | Random | Background` |  |
| `Zaldaryon.Pharos.Server.WeatherDriver` | `Zaldaryon.Pharos.Server.WeatherDriver` | `System.Void SetPrecipitation(System.Nullable<System.Single>)` | `Ticks | Calendar | Random | Background` |  |
| `Zaldaryon.Pharos.Server.WeatherDriver` | `Zaldaryon.Pharos.Server.WeatherDriver` | `System.Void SetWind(System.String, Vintagestory.API.MathTools.BlockPos)` | `Ticks | Calendar | Random | Background` |  |
| `Zaldaryon.Pharos.Server.WeatherDriver` | `Zaldaryon.Pharos.Server.WeatherDriver` | `System.Void StopChanges()` | `Ticks | Calendar | Random | Background` |  |
| `Zaldaryon.Pharos.Server.WeatherDriver` | `Zaldaryon.Pharos.Server.WeatherDriver+Member` | `System.Object Call(System.Object, System.String, System.Object[])` | `Ticks | Calendar | Random | Background` |  |
| `Zaldaryon.Pharos.Server.WeatherDriver` | `Zaldaryon.Pharos.Server.WeatherDriver+Member` | `System.Object Get(System.Object, System.String)` | `Ticks | Calendar | Random | Background` |  |
| `Zaldaryon.Pharos.Server.WeatherDriver` | `Zaldaryon.Pharos.Server.WeatherDriver+Member` | `System.Void Set(System.Object, System.String, System.Object)` | `Ticks | Calendar | Random | Background` |  |
| `Zaldaryon.Pharos.Server.WorldConfigDriver` | `Zaldaryon.Pharos.Server.WorldConfigDriver` | `System.Void Set(System.String, System.String)` | `None` |  |
| `Zaldaryon.Pharos.Server.WorldPhysicsDriver` | `Zaldaryon.Pharos.Server.WorldPhysicsDriver` | `System.IDisposable PauseLighting(System.Nullable<System.TimeSpan>)` | `Ticks | Dt | Background` |  |
| `Zaldaryon.Pharos.Server.WorldPhysicsDriver` | `Zaldaryon.Pharos.Server.WorldPhysicsDriver` | `System.Threading.Tasks.Task ReloadChunksAsync(Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockPos, System.Threading.CancellationToken)` | `Ticks | Dt | Background` |  |
| `Zaldaryon.Pharos.Server.WorldPhysicsDriver` | `Zaldaryon.Pharos.Server.WorldPhysicsDriver` | `System.Threading.Tasks.Task UnloadChunksAsync(Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockPos)` | `Ticks | Dt | Background` |  |
| `Zaldaryon.Pharos.Server.WorldPhysicsDriver` | `Zaldaryon.Pharos.Server.WorldPhysicsDriver` | `System.Threading.Tasks.Task WaitForFallingBlocksAsync(System.Int32, System.Threading.CancellationToken)` | `Ticks | Dt | Background` |  |
| `Zaldaryon.Pharos.Server.WorldPhysicsDriver` | `Zaldaryon.Pharos.Server.WorldPhysicsDriver` | `System.Threading.Tasks.Task WaitForLiquidsSettledAsync(Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockPos, System.Int32, System.Threading.CancellationToken)` | `Ticks | Dt | Background` |  |
| `Zaldaryon.Pharos.Server.WorldPhysicsDriver` | `Zaldaryon.Pharos.Server.WorldPhysicsDriver` | `System.Threading.Tasks.Task WaitForRelightAsync(System.Nullable<System.TimeSpan>, System.Threading.CancellationToken)` | `Ticks | Dt | Background` |  |
| `Zaldaryon.Pharos.Server.WorldPhysicsDriver` | `Zaldaryon.Pharos.Server.WorldPhysicsDriver` | `System.Threading.Tasks.Task<Zaldaryon.Pharos.Server.ExplosionReport> ExplodeAsync(Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.EnumBlastType, System.Double, System.Double, System.Single, System.String, System.Threading.CancellationToken)` | `Ticks | Dt | Background` |  |
| `Zaldaryon.Pharos.Server.WorldPhysicsDriver` | `Zaldaryon.Pharos.Server.WorldPhysicsDriver` | `Zaldaryon.Pharos.Server.LightReading Light(Vintagestory.API.MathTools.BlockPos)` | `Ticks | Dt | Background` |  |
| `Zaldaryon.Pharos.Server.WorldPhysicsDriver` | `Zaldaryon.Pharos.Server.WorldPhysicsDriver` | `Zaldaryon.Pharos.Server.RoomReading Room(Vintagestory.API.MathTools.BlockPos)` | `Ticks | Dt | Background` |  |
| `Zaldaryon.Pharos.Translations.LanguageDriver` | `Zaldaryon.Pharos.Translations.LanguageDriver` | `System.Collections.Generic.IReadOnlyList<Zaldaryon.Pharos.Translations.MissingTranslation> MissingKeysOf(System.String, System.Boolean)` | `None` |  |
| `Zaldaryon.Pharos.Translations.LanguageDriver` | `Zaldaryon.Pharos.Translations.LanguageDriver` | `System.IDisposable Use(System.String)` | `None` |  |
| `Zaldaryon.Pharos.Translations.LanguageDriver` | `Zaldaryon.Pharos.Translations.LanguageDriver` | `System.Void Dispose()` | `None` |  |
| `Zaldaryon.Pharos.Translations.LanguageDriver` | `Zaldaryon.Pharos.Translations.LanguageDriver` | `System.Void Reset()` | `None` |  |
| `Zaldaryon.Pharos.Translations.LanguageDriver` | `Zaldaryon.Pharos.Translations.LanguageDriver` | `Zaldaryon.Pharos.Translations.LanguageLayoutReport LayoutReport(System.String)` | `None` |  |
| `Zaldaryon.Pharos.Translations.LanguageDriver` | `Zaldaryon.Pharos.Translations.LanguageDriver+Restore` | `System.Void Dispose()` | `None` |  |
| `Zaldaryon.Pharos.Translations.LanguageDriver` | `Zaldaryon.Pharos.Translations.LanguageDriver+Restore` | `System.Void Forget()` | `None` |  |
| `Zaldaryon.Pharos.UI.BarrelDialogDriver` | `Zaldaryon.Pharos.UI.BarrelDialogDriver` | `System.Threading.Tasks.Task SealAsync(System.Int32)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.BlockEntityDialogDriver` | `Zaldaryon.Pharos.UI.BlockEntityDialogDriver` | `System.Threading.Tasks.Task ClickSlotAsync(System.Int32, Zaldaryon.Pharos.Input.VirtualMouseButton, System.Boolean, System.Boolean, System.Boolean, System.Int32)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.BlockEntityDialogDriver` | `Zaldaryon.Pharos.UI.BlockEntityDialogDriver` | `System.Threading.Tasks.Task ShiftClickAsync(System.Int32, System.Int32)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.BlockEntityDialogDriver` | `Zaldaryon.Pharos.UI.BlockEntityDialogDriver` | `System.Void Close()` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.CharacterDriver` | `Zaldaryon.Pharos.UI.CharacterDriver` | `System.Collections.Generic.IReadOnlyDictionary<System.String, System.String> Stats()` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.CharacterDriver` | `Zaldaryon.Pharos.UI.CharacterDriver` | `System.String Stat(System.String)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.CharacterDriver` | `Zaldaryon.Pharos.UI.CharacterDriver` | `System.Threading.Tasks.Task CloseAsync(System.Threading.CancellationToken)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.CharacterDriver` | `Zaldaryon.Pharos.UI.CharacterDriver` | `System.Threading.Tasks.Task EquipAsync(System.Int32, Vintagestory.API.Common.EnumCharacterDressType, System.Threading.CancellationToken)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.CharacterDriver` | `Zaldaryon.Pharos.UI.CharacterDriver` | `System.Threading.Tasks.Task OpenAsync(System.Threading.CancellationToken)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.CharacterDriver` | `Zaldaryon.Pharos.UI.CharacterDriver` | `System.Threading.Tasks.Task SwitchTabAsync(System.Int32, System.Threading.CancellationToken)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.CharacterDriver` | `Zaldaryon.Pharos.UI.CharacterDriver` | `System.Threading.Tasks.Task SwitchTabAsync(System.String, System.Threading.CancellationToken)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.CharacterDriver` | `Zaldaryon.Pharos.UI.CharacterDriver` | `Vintagestory.API.Common.ItemStack Gear(Vintagestory.API.Common.EnumCharacterDressType)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.CraftingDriver` | `Zaldaryon.Pharos.UI.CraftingDriver` | `System.String GridCell(System.Int32, System.Int32)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.CraftingDriver` | `Zaldaryon.Pharos.UI.CraftingDriver` | `System.Threading.Tasks.Task CloseAsync(System.Threading.CancellationToken)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.CraftingDriver` | `Zaldaryon.Pharos.UI.CraftingDriver` | `System.Threading.Tasks.Task OpenAsync(System.Threading.CancellationToken)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.CraftingDriver` | `Zaldaryon.Pharos.UI.CraftingDriver` | `System.Threading.Tasks.Task PlaceAsync(System.Int32, System.Int32, System.String, System.Threading.CancellationToken)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.CraftingDriver` | `Zaldaryon.Pharos.UI.CraftingDriver` | `System.Threading.Tasks.Task<System.ValueTuple<System.String, System.Int32>> TakeOutputAsync(System.Threading.CancellationToken)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.GuiDriver` | `Zaldaryon.Pharos.UI.GuiDriver` | `System.Boolean Close(System.String)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.GuiDriver` | `Zaldaryon.Pharos.UI.GuiDriver` | `System.Boolean IsOpen(System.String)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.GuiDriver` | `Zaldaryon.Pharos.UI.GuiDriver` | `System.Collections.Generic.IReadOnlyList<Zaldaryon.Pharos.UI.GuiDialogInfo> OpenDialogs()` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.GuiDriver` | `Zaldaryon.Pharos.UI.GuiDriver` | `System.Collections.Generic.IReadOnlyList<Zaldaryon.Pharos.UI.GuiElementInfo> Elements(System.String)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.GuiDriver` | `Zaldaryon.Pharos.UI.GuiDriver` | `System.Collections.Generic.IReadOnlyList<Zaldaryon.Pharos.UI.GuiTabInfo> Tabs(System.String, System.String)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.GuiDriver` | `Zaldaryon.Pharos.UI.GuiDriver` | `System.Void ClearInput(System.String, System.String)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.GuiDriver` | `Zaldaryon.Pharos.UI.GuiDriver` | `System.Void Click(System.String, System.String, Zaldaryon.Pharos.Input.VirtualMouseButton)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.GuiDriver` | `Zaldaryon.Pharos.UI.GuiDriver` | `System.Void ClickSlot(System.String, System.String, System.Int32, Zaldaryon.Pharos.Input.VirtualMouseButton)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.GuiDriver` | `Zaldaryon.Pharos.UI.GuiDriver` | `System.Void ClickTab(System.String, System.String, System.Int32)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.GuiDriver` | `Zaldaryon.Pharos.UI.GuiDriver` | `System.Void ClickTab(System.String, System.String, System.String)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.GuiDriver` | `Zaldaryon.Pharos.UI.GuiDriver` | `System.Void TypeInto(System.String, System.String, System.String)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.GuiDriver` | `Zaldaryon.Pharos.UI.GuiDriver` | `Zaldaryon.Pharos.UI.BlockEntityDialogDriver BlockEntity(Vintagestory.API.MathTools.BlockPos)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.GuiDriver` | `Zaldaryon.Pharos.UI.GuiDriver` | `Zaldaryon.Pharos.UI.DialogLayout Layout()` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.GuiDriver` | `Zaldaryon.Pharos.UI.GuiDriver` | `Zaldaryon.Pharos.UI.DialogLayout Layout(System.String)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.GuiDriver` | `Zaldaryon.Pharos.UI.GuiDriver` | `Zaldaryon.Pharos.UI.DialogTextStyleSnapshot TextStyles(System.String)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.GuiDriver` | `Zaldaryon.Pharos.UI.GuiDriver` | `Zaldaryon.Pharos.UI.GuiElementInfo Find(System.String, System.String)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.GuiDriver` | `Zaldaryon.Pharos.UI.GuiDriver` | `Zaldaryon.Pharos.UI.GuiSnapshot Snapshot()` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.GuiDriver` | `Zaldaryon.Pharos.UI.GuiDriver` | `Zaldaryon.Pharos.UI.HudReadout HudReadout()` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.GuiDriver` | `Zaldaryon.Pharos.UI.GuiDriver` | `Zaldaryon.Pharos.UI.TextDriver Text(System.String, System.String)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.HandbookDriver` | `Zaldaryon.Pharos.UI.HandbookDriver` | `System.Threading.Tasks.Task CloseAsync(System.Threading.CancellationToken)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.HandbookDriver` | `Zaldaryon.Pharos.UI.HandbookDriver` | `System.Threading.Tasks.Task OpenAsync(System.Threading.CancellationToken)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.HandbookDriver` | `Zaldaryon.Pharos.UI.HandbookDriver` | `System.Threading.Tasks.Task OpenPageAsync(System.String, System.Threading.CancellationToken)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.HandbookDriver` | `Zaldaryon.Pharos.UI.HandbookDriver` | `System.Threading.Tasks.Task WaitUntilLoadedAsync(System.Nullable<System.TimeSpan>, System.Threading.CancellationToken)` | `Ticks | WallClockMeasurement` | Bounds handbook page loading with an elapsed wall-clock timeout while stepping client frames. |
| `Zaldaryon.Pharos.UI.HandbookDriver` | `Zaldaryon.Pharos.UI.HandbookDriver` | `System.Threading.Tasks.Task<System.Collections.Generic.IReadOnlyList<Zaldaryon.Pharos.UI.HandbookPageInfo>> PagesAsync(System.String, System.Threading.CancellationToken)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.HandbookDriver` | `Zaldaryon.Pharos.UI.HandbookDriver` | `System.Threading.Tasks.Task<System.Collections.Generic.IReadOnlyList<Zaldaryon.Pharos.UI.HandbookPageInfo>> SearchAsync(System.String, System.Threading.CancellationToken)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.HudDriver` | `Zaldaryon.Pharos.UI.HudDriver` | `System.Collections.Generic.IReadOnlyList<Zaldaryon.Pharos.UI.HudElementSnapshot> Elements()` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.HudDriver` | `Zaldaryon.Pharos.UI.HudDriver` | `System.Threading.Tasks.Task WaitForAsync(System.Func<Zaldaryon.Pharos.UI.HudDriver, System.Boolean>, System.Int32, System.Threading.CancellationToken)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.HudDriver` | `Zaldaryon.Pharos.UI.HudDriver` | `Zaldaryon.Pharos.UI.HudElementSnapshot Element()` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.SlotsDriver` | `Zaldaryon.Pharos.UI.SlotsDriver` | `System.Threading.Tasks.Task<Zaldaryon.Pharos.UI.SlotDiff> ClickAsync(System.Int32, Zaldaryon.Pharos.Input.VirtualMouseButton, System.Boolean, System.Boolean, System.Boolean, System.Int32)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.SlotsDriver` | `Zaldaryon.Pharos.UI.SlotsDriver` | `System.Threading.Tasks.Task<Zaldaryon.Pharos.UI.SlotDiff> DoubleClickAsync(System.Int32, System.Int32)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.SlotsDriver` | `Zaldaryon.Pharos.UI.SlotsDriver` | `System.Threading.Tasks.Task<Zaldaryon.Pharos.UI.SlotDiff> DropAsync(System.Int32, System.Boolean, System.Int32)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.SlotsDriver` | `Zaldaryon.Pharos.UI.SlotsDriver` | `System.Threading.Tasks.Task<Zaldaryon.Pharos.UI.SlotDiff> HotbarSwapAsync(System.Int32, System.Int32, System.Int32)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.SlotsDriver` | `Zaldaryon.Pharos.UI.SlotsDriver` | `System.Threading.Tasks.Task<Zaldaryon.Pharos.UI.SlotDiff> WheelAsync(System.Int32, System.Int32, System.Int32)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.SlotsDriver` | `Zaldaryon.Pharos.UI.SlotsDriver` | `System.ValueTuple<System.String, System.Int32> Backpack(System.Int32)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.TextDriver` | `Zaldaryon.Pharos.UI.TextDriver` | `System.Void Backspace(System.Int32)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.TextDriver` | `Zaldaryon.Pharos.UI.TextDriver` | `System.Void ClearSelection()` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.TextDriver` | `Zaldaryon.Pharos.UI.TextDriver` | `System.Void Copy()` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.TextDriver` | `Zaldaryon.Pharos.UI.TextDriver` | `System.Void Cut()` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.TextDriver` | `Zaldaryon.Pharos.UI.TextDriver` | `System.Void Delete(System.Int32)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.TextDriver` | `Zaldaryon.Pharos.UI.TextDriver` | `System.Void End()` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.TextDriver` | `Zaldaryon.Pharos.UI.TextDriver` | `System.Void Home()` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.TextDriver` | `Zaldaryon.Pharos.UI.TextDriver` | `System.Void ImeCommit(System.String)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.TextDriver` | `Zaldaryon.Pharos.UI.TextDriver` | `System.Void MoveCaret(System.Int32)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.TextDriver` | `Zaldaryon.Pharos.UI.TextDriver` | `System.Void Paste()` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.TextDriver` | `Zaldaryon.Pharos.UI.TextDriver` | `System.Void Select(System.Int32, System.Int32)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.TextDriver` | `Zaldaryon.Pharos.UI.TextDriver` | `System.Void SelectAll()` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.TextDriver` | `Zaldaryon.Pharos.UI.TextDriver` | `System.Void SetCaret(System.Int32)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.TextDriver` | `Zaldaryon.Pharos.UI.TextDriver` | `System.Void SetCaret(System.Int32, System.Int32)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.TextDriver` | `Zaldaryon.Pharos.UI.TextDriver` | `System.Void Type(System.String)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.WorldMapDriver` | `Zaldaryon.Pharos.UI.WorldMapDriver` | `System.Collections.Generic.IReadOnlyList<Zaldaryon.Pharos.UI.MapLayerInfo> Layers()` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.WorldMapDriver` | `Zaldaryon.Pharos.UI.WorldMapDriver` | `System.Collections.Generic.IReadOnlyList<Zaldaryon.Pharos.UI.MapMarkerInfo> Markers(System.String)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.WorldMapDriver` | `Zaldaryon.Pharos.UI.WorldMapDriver` | `System.Threading.Tasks.Task CloseAsync(System.Threading.CancellationToken)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.WorldMapDriver` | `Zaldaryon.Pharos.UI.WorldMapDriver` | `System.Threading.Tasks.Task OpenAsync(System.Threading.CancellationToken)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.WorldMapDriver` | `Zaldaryon.Pharos.UI.WorldMapDriver` | `System.Threading.Tasks.Task RemoveWaypointAsync(System.String, System.Threading.CancellationToken)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.WorldMapDriver` | `Zaldaryon.Pharos.UI.WorldMapDriver` | `System.Threading.Tasks.Task SetLayerGroupActiveAsync(System.String, System.Boolean, System.Threading.CancellationToken)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.WorldMapDriver` | `Zaldaryon.Pharos.UI.WorldMapDriver` | `System.Threading.Tasks.Task SetMinimapAsync(System.Boolean, System.Threading.CancellationToken)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.WorldMapDriver` | `Zaldaryon.Pharos.UI.WorldMapDriver` | `System.Threading.Tasks.Task SetSizeAsync(System.Int32, System.Int32, System.Threading.CancellationToken)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.WorldMapDriver` | `Zaldaryon.Pharos.UI.WorldMapDriver` | `System.Threading.Tasks.Task<Zaldaryon.Pharos.UI.WaypointInfo> AddWaypointAsync(Vintagestory.API.MathTools.BlockPos, System.String, System.String, System.String, System.Boolean, System.Threading.CancellationToken)` | `Ticks` |  |
| `Zaldaryon.Pharos.UI.WorldMapDriver` | `Zaldaryon.Pharos.UI.WorldMapDriver` | `System.Threading.Tasks.Task<Zaldaryon.Pharos.UI.WaypointInfo> AddWaypointAsync(Vintagestory.API.MathTools.Vec3d, System.String, System.String, System.String, System.Boolean, System.Threading.CancellationToken)` | `Ticks` |  |
| `Zaldaryon.Pharos.Visual.CameraPathDriver` | `Zaldaryon.Pharos.Visual.CameraPathDriver` | `System.Void Save(System.String, System.Collections.Generic.IEnumerable<Zaldaryon.Pharos.Visual.CameraPathPoint>)` | `Ticks` |  |
| `Zaldaryon.Pharos.Visual.CameraPathDriver` | `Zaldaryon.Pharos.Visual.CameraPathDriver` | `Zaldaryon.Pharos.Visual.CameraPath Load(System.String)` | `Ticks` |  |
| `Zaldaryon.Pharos.Visual.ScreenshotDriver` | `Zaldaryon.Pharos.Visual.ScreenshotDriver` | `System.Threading.Tasks.Task<System.String> TakeAsync(System.Boolean, System.Int32, System.Threading.CancellationToken)` | `Ticks` |  |
| `Zaldaryon.Pharos.Visual.VideoRecorderDriver` | `Zaldaryon.Pharos.Visual.VideoRecorderDriver` | `System.Threading.Tasks.Task<Zaldaryon.Pharos.Visual.VideoRecordingResult> RecordAsync(System.Int32, System.Threading.CancellationToken)` | `Ticks` |  |
| `Zaldaryon.Pharos.Visual.VideoRecorderDriver` | `Zaldaryon.Pharos.Visual.VideoRecorderDriver+StubAviWriter` | `System.Void AddFrame()` | `Ticks` |  |
| `Zaldaryon.Pharos.Visual.VideoRecorderDriver` | `Zaldaryon.Pharos.Visual.VideoRecorderDriver+StubAviWriter` | `System.Void Close()` | `Ticks` |  |
| `Zaldaryon.Pharos.Visual.VideoRecorderDriver` | `Zaldaryon.Pharos.Visual.VideoRecorderDriver+StubAviWriter` | `System.Void Open(System.String, System.Int32, System.Int32)` | `Ticks` |  |
