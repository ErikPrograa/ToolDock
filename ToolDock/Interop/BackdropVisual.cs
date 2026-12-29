using System.Numerics;
using System.Runtime.InteropServices;

namespace ToolDock.Interop;

/// <summary>
/// Blurred view of whatever is behind a window, clipped to a rounded rectangle.
/// It calls Windows.UI.Composition through its COM tables because that API is the only one that
/// clips the blur to an arbitrary radius: the classic accent policy ignores window regions, and
/// DWM corners are fixed at 8 px. Referencing the Windows SDK projection instead would add about
/// 25 MB to the portable executable.
/// </summary>
internal sealed unsafe class BackdropVisual : IDisposable
{
    // WinRT objects start with three IUnknown and three IInspectable methods.
    private const int FirstMethod = 6;
    private const string EffectSourceName = "backdrop";

    private static readonly Guid IidCompositor = new("b403ca50-7f8c-4e83-985f-cc45060036d8");
    private static readonly Guid IidCompositor3 = new("c9dd8ef0-6eb1-4e3c-a658-675d9c64d4ab");
    private static readonly Guid IidCompositor7 = new("d3483fad-9a12-53ba-bfc8-88b7ff7977c6");
    private static readonly Guid IidCompositorDesktopInterop = new("29e691fa-4567-4dca-b319-d0f207eb6807");
    private static readonly Guid IidCompositionTarget = new("a1bea8ba-d726-4663-8129-6b5e7927ffa6");
    private static readonly Guid IidVisual = new("117e202d-a859-4c89-873b-c2aa566788e3");
    private static readonly Guid IidBrush = new("ab0d7608-30c0-40e9-b568-b60a6bd1fb46");
    private static readonly Guid IidClip = new("1ccd2a52-cfc7-4ace-9983-146bb8eb6a3c");
    private static readonly Guid IidRectangleClip = new("b3e7549e-00b4-5b53-8be8-353f6c433101");
    private static readonly Guid IidEffectSourceParameterFactory = new("b3d9f276-aba3-4724-acf3-d0397464db1c");
    private static readonly Guid IidPropertyValueStatics = new("629bdbc8-d932-4ff4-96b9-8d96c5c1e858");
    private static readonly Guid IidPropertyValue = new("4bd682dd-7554-40e9-9a9b-82654ede7e62");
    private static readonly Guid GaussianBlurEffect = new("1feb6d69-2fe6-4ac9-8c58-1d7f93e7a6a5");
    private static readonly Guid SaturationEffect = new("5cb2d9cf-327d-459f-a0ce-40c0b2086bf7");

    // One compositor and dispatcher queue per process, created on the UI thread on first use.
    private static IntPtr _dispatcherQueue;
    private static IntPtr _compositor;

    private IntPtr _target;
    private IntPtr _visual;
    private IntPtr _clip;

    /// <summary>
    /// Attaches the backdrop to a window created with <see cref="User32.WS_EX_NOREDIRECTIONBITMAP"/>.
    /// Throws if this version of Windows does not support it.
    /// </summary>
    public BackdropVisual(IntPtr hwnd, bool acrylic)
    {
        try
        {
            EnsureCompositor();
            User32.EnableHostBackdrop(hwnd);

            var interop = Query(_compositor, IidCompositorDesktopInterop);
            IntPtr desktopTarget;
            // Plain IUnknown interface: its first method comes right after the three of IUnknown.
            var result = ((delegate* unmanaged<IntPtr, IntPtr, int, IntPtr*, int>)Method(interop, 3 - FirstMethod))(
                interop, hwnd, 1, &desktopTarget);
            Marshal.Release(interop);
            Marshal.ThrowExceptionForHR(result);
            _target = QueryAndRelease(desktopTarget, IidCompositionTarget);

            var sprite = Get(_compositor, 16); // ICompositor.CreateSpriteVisual
            var brush = CreateBrush(acrylic);
            Set(sprite, 1, brush); // ISpriteVisual.Brush
            Marshal.Release(brush);
            _visual = QueryAndRelease(sprite, IidVisual);

            var compositor7 = Query(_compositor, IidCompositor7);
            _clip = QueryAndRelease(Get(compositor7, 2), IidRectangleClip); // ICompositor7.CreateRectangleClip
            Marshal.Release(compositor7);
            var clip = Query(_clip, IidClip);
            Set(_visual, 9, clip); // IVisual.Clip
            Marshal.Release(clip);
            Set(_target, 1, _visual); // ICompositionTarget.Root
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Places the blurred area inside the window. All values are physical pixels.</summary>
    public void Update(Vector2 offset, Vector2 size, float topLeft, float topRight, float bottomRight, float bottomLeft)
    {
        Marshal.ThrowExceptionForHR(((delegate* unmanaged<IntPtr, Vector3, int>)Method(_visual, 15))(
            _visual, new Vector3(offset, 0))); // IVisual.Offset
        SetVector(_visual, 30, size); // IVisual.Size

        // IRectangleClip: right, bottom and the radius of each corner. Left and top stay at 0.
        SetFloat(_clip, 9, size.X);
        SetFloat(_clip, 1, size.Y);
        SetVector(_clip, 13, new Vector2(topLeft));
        SetVector(_clip, 15, new Vector2(topRight));
        SetVector(_clip, 5, new Vector2(bottomRight));
        SetVector(_clip, 3, new Vector2(bottomLeft));
    }

    public void Dispose()
    {
        Release(ref _clip);
        Release(ref _visual);
        Release(ref _target);
    }

    private static void EnsureCompositor()
    {
        if (_compositor != IntPtr.Zero)
        {
            return;
        }

        if (_dispatcherQueue == IntPtr.Zero)
        {
            var options = new DispatcherQueueOptions
            {
                Size = Marshal.SizeOf<DispatcherQueueOptions>(),
                ThreadType = 2 // DQTYPE_THREAD_CURRENT
            };
            Marshal.ThrowExceptionForHR(CreateDispatcherQueueController(options, out _dispatcherQueue));
        }

        IntPtr instance = IntPtr.Zero;
        WithString("Windows.UI.Composition.Compositor", name =>
            Marshal.ThrowExceptionForHR(RoActivateInstance(name, out instance)));
        _compositor = QueryAndRelease(instance, IidCompositor);
    }

    /// <summary>
    /// Windows already blurs the host backdrop, so Blur uses it as is. Acrylic blurs it further and
    /// raises its saturation, like the Fluent material.
    /// </summary>
    private static IntPtr CreateBrush(bool acrylic)
    {
        var compositor3 = Query(_compositor, IidCompositor3);
        var backdrop = QueryAndRelease(Get(compositor3, 0), IidBrush); // ICompositor3.CreateHostBackdropBrush
        Marshal.Release(compositor3);
        if (!acrylic)
        {
            return backdrop;
        }

        var source = IntPtr.Zero;
        WithString(EffectSourceName, name =>
        {
            var factory = GetFactory("Windows.UI.Composition.CompositionEffectSourceParameter", IidEffectSourceParameterFactory);
            source = QueryAndRelease(GetWith(factory, 0, name), typeof(IGraphicsEffectSource).GUID);
            Marshal.Release(factory);
        });

        // Property order is the one of the Direct2D effect: deviation, optimization, border mode (hard).
        var blur = new GraphicsEffect(GaussianBlurEffect, source, 30f, 0u, 1u);
        var blurSource = Marshal.GetComInterfaceForObject<GraphicsEffect, IGraphicsEffectSource>(blur);
        var saturation = new GraphicsEffect(SaturationEffect, blurSource, 1.5f);
        var effect = Marshal.GetComInterfaceForObject<GraphicsEffect, IGraphicsEffect>(saturation);
        var effectFactory = GetWith(_compositor, 5, effect); // ICompositor.CreateEffectFactory
        Marshal.Release(effect);
        Marshal.Release(blurSource);
        Marshal.Release(source);
        var effectBrush = Get(effectFactory, 0); // ICompositionEffectFactory.CreateBrush
        Marshal.Release(effectFactory);
        WithString(EffectSourceName, name => // ICompositionEffectBrush.SetSourceParameter
            Marshal.ThrowExceptionForHR(((delegate* unmanaged<IntPtr, IntPtr, IntPtr, int>)Method(effectBrush, 1))(
                effectBrush, name, backdrop)));
        Marshal.Release(backdrop);
        return QueryAndRelease(effectBrush, IidBrush);
    }

    internal static IntPtr CreatePropertyValue(object value)
    {
        var statics = GetFactory("Windows.Foundation.PropertyValue", IidPropertyValueStatics);
        IntPtr result;
        var status = value is float number
            ? ((delegate* unmanaged<IntPtr, float, IntPtr*, int>)Method(statics, 8))(statics, number, &result)
            : ((delegate* unmanaged<IntPtr, uint, IntPtr*, int>)Method(statics, 5))(statics, (uint)value, &result);
        Marshal.Release(statics);
        Marshal.ThrowExceptionForHR(status);
        return QueryAndRelease(result, IidPropertyValue);
    }

    private static IntPtr GetFactory(string className, Guid iid)
    {
        var factory = IntPtr.Zero;
        WithString(className, name =>
            Marshal.ThrowExceptionForHR(RoGetActivationFactory(name, in iid, out factory)));
        return factory;
    }

    private static void WithString(string value, Action<IntPtr> use)
    {
        Marshal.ThrowExceptionForHR(WindowsCreateString(value, value.Length, out var handle));
        try
        {
            use(handle);
        }
        finally
        {
            WindowsDeleteString(handle);
        }
    }

    private static void* Method(IntPtr instance, int index) => (*(void***)instance)[FirstMethod + index];

    private static IntPtr Get(IntPtr instance, int index)
    {
        IntPtr result;
        Marshal.ThrowExceptionForHR(((delegate* unmanaged<IntPtr, IntPtr*, int>)Method(instance, index))(instance, &result));
        return result;
    }

    private static IntPtr GetWith(IntPtr instance, int index, IntPtr argument)
    {
        IntPtr result;
        Marshal.ThrowExceptionForHR(((delegate* unmanaged<IntPtr, IntPtr, IntPtr*, int>)Method(instance, index))(
            instance, argument, &result));
        return result;
    }

    private static void Set(IntPtr instance, int index, IntPtr value) =>
        Marshal.ThrowExceptionForHR(((delegate* unmanaged<IntPtr, IntPtr, int>)Method(instance, index))(instance, value));

    private static void SetFloat(IntPtr instance, int index, float value) =>
        Marshal.ThrowExceptionForHR(((delegate* unmanaged<IntPtr, float, int>)Method(instance, index))(instance, value));

    private static void SetVector(IntPtr instance, int index, Vector2 value) =>
        Marshal.ThrowExceptionForHR(((delegate* unmanaged<IntPtr, Vector2, int>)Method(instance, index))(instance, value));

    private static IntPtr Query(IntPtr instance, Guid iid)
    {
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(instance, in iid, out var result));
        return result;
    }

    private static IntPtr QueryAndRelease(IntPtr instance, Guid iid)
    {
        try
        {
            return Query(instance, iid);
        }
        finally
        {
            Marshal.Release(instance);
        }
    }

    private static void Release(ref IntPtr instance)
    {
        if (instance != IntPtr.Zero)
        {
            Marshal.Release(instance);
            instance = IntPtr.Zero;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DispatcherQueueOptions
    {
        public int Size;
        public int ThreadType;
        public int ApartmentType;
    }

    [DllImport("coremessaging.dll")]
    private static extern int CreateDispatcherQueueController(DispatcherQueueOptions options, out IntPtr controller);

    [DllImport("combase.dll")]
    private static extern int RoActivateInstance(IntPtr className, out IntPtr instance);

    [DllImport("combase.dll")]
    private static extern int RoGetActivationFactory(IntPtr className, in Guid iid, out IntPtr factory);

    [DllImport("combase.dll", CharSet = CharSet.Unicode)]
    private static extern int WindowsCreateString(string value, int length, out IntPtr handle);

    [DllImport("combase.dll")]
    private static extern int WindowsDeleteString(IntPtr handle);
}

/// <summary>
/// Describes a Direct2D effect to the compositor. The interfaces are declared with their
/// IInspectable methods because .NET no longer adds them, and these types must stay public and
/// not nested: otherwise .NET does not expose them to COM and the acrylic effect cannot be created.
/// </summary>
[ComVisible(true)]
[ClassInterface(ClassInterfaceType.None)]
public sealed class GraphicsEffect(Guid effectId, IntPtr source, params object[] properties)
    : IGraphicsEffect, IGraphicsEffectSource, IGraphicsEffectD2D1Interop
{
    private const int InvalidArgument = unchecked((int)0x80070057);

    public int GetIids(out uint count, out IntPtr iids)
    {
        count = 0;
        iids = IntPtr.Zero;
        return 0;
    }

    public int GetRuntimeClassName(out IntPtr name)
    {
        name = IntPtr.Zero;
        return 0;
    }

    public int GetTrustLevel(out int level)
    {
        level = 0;
        return 0;
    }

    public int GetName(out IntPtr name)
    {
        name = IntPtr.Zero;
        return 0;
    }

    public int SetName(IntPtr name) => 0;

    public int GetEffectId(out Guid id)
    {
        id = effectId;
        return 0;
    }

    public int GetNamedPropertyMapping(string name, out uint index, out int mapping)
    {
        index = 0;
        mapping = 0;
        return InvalidArgument; // Nothing here is animated by name.
    }

    public int GetPropertyCount(out uint count)
    {
        count = (uint)properties.Length;
        return 0;
    }

    public int GetProperty(uint index, out IntPtr value)
    {
        value = BackdropVisual.CreatePropertyValue(properties[index]);
        return 0;
    }

    public int GetSource(uint index, out IntPtr effectSource)
    {
        Marshal.AddRef(source);
        effectSource = source;
        return 0;
    }

    public int GetSourceCount(out uint count)
    {
        count = 1;
        return 0;
    }
}

[ComVisible(true)]
[Guid("2d8f9ddc-4339-4eb9-9216-f9deb75658a2")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IGraphicsEffectSource
{
    [PreserveSig] int GetIids(out uint count, out IntPtr iids);
    [PreserveSig] int GetRuntimeClassName(out IntPtr name);
    [PreserveSig] int GetTrustLevel(out int level);
}

[ComVisible(true)]
[Guid("cb51c0ce-8fe6-4636-b202-861faa07d8f3")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IGraphicsEffect
{
    [PreserveSig] int GetIids(out uint count, out IntPtr iids);
    [PreserveSig] int GetRuntimeClassName(out IntPtr name);
    [PreserveSig] int GetTrustLevel(out int level);
    [PreserveSig] int GetName(out IntPtr name);
    [PreserveSig] int SetName(IntPtr name);
}

[ComVisible(true)]
[Guid("2fc57384-a068-44d7-a331-30982fcf7177")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IGraphicsEffectD2D1Interop
{
    [PreserveSig] int GetEffectId(out Guid id);
    [PreserveSig] int GetNamedPropertyMapping([MarshalAs(UnmanagedType.LPWStr)] string name, out uint index, out int mapping);
    [PreserveSig] int GetPropertyCount(out uint count);
    [PreserveSig] int GetProperty(uint index, out IntPtr value);
    [PreserveSig] int GetSource(uint index, out IntPtr effectSource);
    [PreserveSig] int GetSourceCount(out uint count);
}
