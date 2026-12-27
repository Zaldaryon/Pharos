using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using OpenTK.Graphics.OpenGL;
using Zaldaryon.Pharos.Inspection;
using Zaldaryon.Pharos.Memory;

namespace Zaldaryon.Pharos.Graphics;

/// <summary>
/// Lifetime inventory of one engine client's GL context. Observe creation/deletion through the
/// same hooks as leak tracking; inspect actual driver storage only at an explicit snapshot.
/// </summary>
internal sealed class GlMemoryTracker
{
    [ThreadStatic]
    private static GlMemoryTracker? t_current;
    private static readonly object s_gate = new();
    private static bool s_installed;
    private readonly Dictionary<(GlResourceKind Kind, uint Id), Entry> _live = [];
    private bool _sampling;

    private sealed class Entry(Type[] callers)
    {
        public Type[] Callers { get; } = callers;
        public int Target { get; set; }
    }

    internal static GlMemoryTracker? Current => t_current;
    internal int RuntimeAtlasesCreated { get; private set; }

    internal static void Start()
    {
        GlResourceHooks.Install();
        lock (s_gate)
        {
            if (!s_installed)
            {
                Harmony harmony = new("zaldaryon.pharos.gl-storage");
                InstallBindHooks(harmony, typeof(GL), "BindTexture", typeof(TextureTarget), nameof(BindInt), nameof(BindUInt));
                InstallBindHooks(harmony, typeof(OpenTK.Graphics.OpenGL4.GL), "BindTexture", typeof(OpenTK.Graphics.OpenGL4.TextureTarget), nameof(BindInt4), nameof(BindUInt4));
                InstallBindHooks(harmony, typeof(GL), "BindBuffer", typeof(BufferTarget), nameof(BindBufferInt), nameof(BindBufferUInt));
                InstallBindHooks(harmony, typeof(OpenTK.Graphics.OpenGL4.GL), "BindBuffer", typeof(OpenTK.Graphics.OpenGL4.BufferTarget), nameof(BindBufferInt), nameof(BindBufferUInt));
                InstallBindHooks(harmony, typeof(GL), "BindRenderbuffer", typeof(RenderbufferTarget), nameof(BindRenderbufferInt), nameof(BindRenderbufferUInt));
                InstallBindHooks(harmony, typeof(OpenTK.Graphics.OpenGL4.GL), "BindRenderbuffer", typeof(OpenTK.Graphics.OpenGL4.RenderbufferTarget), nameof(BindRenderbufferInt), nameof(BindRenderbufferUInt));
                InstallCreateTextureHooks(harmony, typeof(GL), typeof(TextureTarget), nameof(CreateTextureInt), nameof(CreateTextureUInt));
                InstallCreateTextureHooks(harmony, typeof(OpenTK.Graphics.OpenGL4.GL), typeof(OpenTK.Graphics.OpenGL4.TextureTarget), nameof(CreateTextureInt4), nameof(CreateTextureUInt4));
                s_installed = true;
            }
        }
        t_current = new GlMemoryTracker();
    }

    internal static void Stop() => t_current = null;

    private static void InstallBindHooks(Harmony harmony, Type gl, string name, Type target, string signed, string unsigned)
    {
        foreach ((Type id, string hook) in new[] { (typeof(int), signed), (typeof(uint), unsigned) })
        {
            // Binding takes place on the context's owning thread. No driver queries or allocations
            // here, including when vanilla binds an already known texture during a draw.
            MethodInfo? method = gl.GetMethod(name, [target, id]);
            if (method != null)
                harmony.Patch(method, postfix: new HarmonyMethod(typeof(GlMemoryTracker), hook));
        }
    }

    private static void InstallCreateTextureHooks(Harmony harmony, Type gl, Type target, string signed, string unsigned)
    {
        foreach ((Type id, string hook) in new[] { (typeof(int), signed), (typeof(uint), unsigned) })
        {
            MethodInfo? method = gl.GetMethod("CreateTextures", [target, typeof(int), id.MakeByRefType()]);
            if (method != null)
                harmony.Patch(method, postfix: new HarmonyMethod(typeof(GlMemoryTracker), hook));
        }
    }

    private static void CreateTextureInt(TextureTarget __0, int __1, ref int __2) =>
        RegisterTextures((int)__0, __1, ref Unsafe.As<int, uint>(ref __2));
    private static void CreateTextureUInt(TextureTarget __0, int __1, ref uint __2) =>
        RegisterTextures((int)__0, __1, ref __2);
    private static void CreateTextureInt4(OpenTK.Graphics.OpenGL4.TextureTarget __0, int __1, ref int __2) =>
        RegisterTextures((int)__0, __1, ref Unsafe.As<int, uint>(ref __2));
    private static void CreateTextureUInt4(OpenTK.Graphics.OpenGL4.TextureTarget __0, int __1, ref uint __2) =>
        RegisterTextures((int)__0, __1, ref __2);

    private static void RegisterTextures(int target, int count, ref uint first)
    {
        if (t_current is not { } tracker) return;
        for (int index = 0; index < count; index++)
        {
            uint id = Unsafe.Add(ref first, index);
            tracker.Created(GlResourceKind.Texture, id);
            tracker.Bound(target, id);
        }
    }

    private static void BindInt4(OpenTK.Graphics.OpenGL4.TextureTarget __0, int __1) => t_current?.Bound((int)__0, (uint)__1);
    private static void BindUInt4(OpenTK.Graphics.OpenGL4.TextureTarget __0, uint __1) => t_current?.Bound((int)__0, __1);
    private static void BindInt(OpenTK.Graphics.OpenGL.TextureTarget __0, int __1) => t_current?.Bound((int)__0, (uint)__1);
    private static void BindUInt(OpenTK.Graphics.OpenGL.TextureTarget __0, uint __1) => t_current?.Bound((int)__0, __1);

    private static void BindBufferInt(int __1) => t_current?.BoundObject(GlResourceKind.Buffer, (uint)__1);
    private static void BindBufferUInt(uint __1) => t_current?.BoundObject(GlResourceKind.Buffer, __1);
    private static void BindRenderbufferInt(int __1) => t_current?.BoundObject(GlResourceKind.Renderbuffer, (uint)__1);
    private static void BindRenderbufferUInt(uint __1) => t_current?.BoundObject(GlResourceKind.Renderbuffer, __1);

    private void BoundObject(GlResourceKind kind, uint id)
    {
        if (!_sampling && id != 0 && !_live.ContainsKey((kind, id))) Created(kind, id);
    }

    internal void Created(GlResourceKind kind, uint id)
    {
        if (id == 0 || kind is not (GlResourceKind.Buffer or GlResourceKind.Texture or GlResourceKind.Renderbuffer)
            || _live.ContainsKey((kind, id))) return;
        // Creation is the ownership boundary. Do not take a stack on every draw or upload.
        StackFrame[] frames = new StackTrace(false).GetFrames() ?? [];
        Type[] callers = frames.Select(frame => frame.GetMethod()?.DeclaringType).OfType<Type>().Distinct().ToArray();
        _live.Add((kind, id), new Entry(callers));
        if (kind == GlResourceKind.Texture && frames.Any(frame => frame.GetMethod()?.Name == "RuntimeCreateNewAtlas"))
            RuntimeAtlasesCreated++;
    }

    internal void Deleted(GlResourceKind kind, uint id) => _live.Remove((kind, id));

    internal void Bound(int target, uint id)
    {
        if (_sampling || id == 0) return;
        if (!_live.TryGetValue((GlResourceKind.Texture, id), out Entry? entry))
        {
            Created(GlResourceKind.Texture, id);
            entry = _live[(GlResourceKind.Texture, id)];
        }
        if (entry.Target == 0) entry.Target = target;
    }

    internal VramSnapshot Snapshot(string testbed, ModOwners owners)
    {
        Dictionary<GlResourceKind, long> kinds = new()
        {
            [GlResourceKind.Buffer] = 0,
            [GlResourceKind.Texture] = 0,
            [GlResourceKind.Renderbuffer] = 0,
        };
        Dictionary<string, long> mods = new(StringComparer.Ordinal);
        int unmeasured = 0;
        _sampling = true;
        try
        {
            foreach (var pair in _live)
            {
                (GlResourceKind kind, uint id) = pair.Key;
                Entry entry = pair.Value;
                long? bytes = Storage(kind, unchecked((int)id), entry.Target);
                if (bytes == null)
                {
                    unmeasured++;
                    continue;
                }
                kinds[kind] = checked(kinds[kind] + bytes.Value);
                string owner = entry.Callers.Select(owners.OfType).FirstOrDefault(mod => mod != null) ?? "unattributed";
                mods[owner] = checked(mods.GetValueOrDefault(owner) + bytes.Value);
            }
        }
        finally { _sampling = false; }
        return new VramSnapshot(testbed, kinds, mods, unmeasured);
    }

    private static long? Storage(GlResourceKind kind, int id, int target) => kind switch
    {
        GlResourceKind.Buffer => GL.IsBuffer(id) ? BufferBytes(id) : 0,
        GlResourceKind.Texture => GL.IsTexture(id) ? TextureBytes(id, target) : 0,
        GlResourceKind.Renderbuffer => GL.IsRenderbuffer(id) ? RenderbufferBytes(id) : 0,
        _ => null,
    };

    private static long BufferBytes(int id)
    {
        // COPY_READ_BUFFER is independent of the VAO and the game's render bindings.
        GL.GetInteger((GetPName)0x8F36, out int previous);
        try
        {
            GL.BindBuffer(BufferTarget.CopyReadBuffer, id);
            GL.GetBufferParameter(BufferTarget.CopyReadBuffer, BufferParameterName.BufferSize, out long bytes);
            return bytes;
        }
        finally { GL.BindBuffer(BufferTarget.CopyReadBuffer, previous); }
    }

    private static long RenderbufferBytes(int id)
    {
        GL.GetInteger(GetPName.RenderbufferBinding, out int previous);
        try
        {
            GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, id);
            int Read(int parameter)
            {
                GL.GetRenderbufferParameter(RenderbufferTarget.Renderbuffer, (RenderbufferParameterName)parameter, out int value);
                return value;
            }
            int bits = Read(0x8D50) + Read(0x8D51) + Read(0x8D52) + Read(0x8D53) + Read(0x8D54) + Read(0x8D55);
            return StorageBytes(Read(0x8D42), Read(0x8D43), 1, bits, Math.Max(1, Read(0x8CAB)));
        }
        finally { GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, previous); }
    }

    private static long? TextureBytes(int id, int target)
    {
        // Targets, binding queries and maximum mip-level dimensions from the GL core specification.
        // Buffer textures alias buffer storage and must not be charged a second time.
        if (target == 0x8C2A) return 0;
        (int binding, int maximum, bool mipmapped) = target switch
        {
            0x0DE0 => (0x8068, 0x0D33, true), // 1D
            0x0DE1 => (0x8069, 0x0D33, true), // 2D
            0x806F => (0x806A, 0x8073, true), // 3D
            0x8513 => (0x8514, 0x851C, true), // cube
            0x84F5 => (0x84F6, 0x84F8, false), // rectangle
            0x8C18 => (0x8C1C, 0x0D33, true), // 1D array
            0x8C1A => (0x8C1D, 0x0D33, true), // 2D array
            0x9009 => (0x900A, 0x851C, true), // cube array
            0x9100 => (0x9104, 0x0D33, false), // 2D multisample
            0x9102 => (0x9105, 0x0D33, false), // 2D multisample array
            _ => (0, 0, false),
        };
        if (binding == 0) return null;
        TextureTarget textureTarget = (TextureTarget)target;
        GL.GetInteger((GetPName)binding, out int previous);
        try
        {
            GL.BindTexture(textureTarget, id);
            int levels = 1;
            if (mipmapped)
            {
                GL.GetInteger((GetPName)maximum, out int size);
                while (size > 1) { size >>= 1; levels++; }
            }
            int faces = target == 0x8513 ? 6 : 1;
            long total = 0;
            for (int face = 0; face < faces; face++)
            {
                TextureTarget image = faces == 6 ? (TextureTarget)(0x8515 + face) : textureTarget;
                for (int level = 0; level < levels; level++)
                {
                    int Read(int parameter)
                    {
                        GL.GetTexLevelParameter(image, level, (GetTextureParameter)parameter, out int value);
                        return value;
                    }
                    int width = Read(0x1000);
                    if (width <= 0) continue;
                    int height = target == 0x0DE0 ? 1 : Read(0x1001);
                    int depth = target is 0x806F or 0x8C1A or 0x9009 or 0x9102 ? Read(0x8071) : 1;
                    if (Read(0x86A1) != 0) // TEXTURE_COMPRESSED
                    {
                        total = checked(total + Read(0x86A0)); // TEXTURE_COMPRESSED_IMAGE_SIZE
                        continue;
                    }
                    int bits = Read(0x805C) + Read(0x805D) + Read(0x805E) + Read(0x805F) + Read(0x884A) + Read(0x88F1);
                    int samples = target is 0x9100 or 0x9102 ? Math.Max(1, Read(0x9106)) : 1;
                    total = checked(total + StorageBytes(width, height, depth, bits, samples));
                }
            }
            return total;
        }
        finally { GL.BindTexture(textureTarget, previous); }
    }

    internal static long StorageBytes(int width, int height, int depth, int bits, int samples) =>
        checked((long)width * height * depth * ((bits + 7) / 8) * samples);
}
