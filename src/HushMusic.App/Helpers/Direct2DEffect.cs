using System.Runtime.InteropServices;
using Windows.Foundation;
using Windows.Graphics.Effects;
using WinRT;

namespace HushMusic.App.Helpers;

/// <summary>
/// Direct2D effects for Composition effect brushes, without Win2D. Composition takes any <see cref="IGraphicsEffect"/>
/// that also describes itself to Direct2D through <c>IGraphicsEffectD2D1Interop</c> (the effect's CLSID, its property
/// values and its sources); Win2D's effect classes are exactly that. These are the smallest such objects, for the few
/// effects the app uses (Gaussian blur, colour matrix, composite, 2D transform), written as plain native COM objects.
/// </summary>
/// <remarks>
/// <para>
/// Composition reads a description once, when the effect factory is made, and the factory is what gets reused. The
/// objects are tiny and few (one per kind of effect brush), so they are never freed and reference counting is a no-op.
/// </para>
/// <para>
/// Property values are what Direct2D expects at each index of the effect's <c>D2D1_*_PROP</c> enum (d2d1effects.h),
/// already converted: enums as <c>uint</c>, <c>BOOL</c> as <c>bool</c>, vectors and matrices as a <c>float[]</c> in
/// memory order. Every property of an effect is given, in index order, as Win2D does.
/// </para>
/// </remarks>
internal static class Direct2DEffect
{
    private const int S_OK = 0;
    private const int E_NOINTERFACE = unchecked((int)0x80004002);
    private const int E_INVALIDARG = unchecked((int)0x80070057);
    private const int E_FAIL = unchecked((int)0x80004005);

    // GRAPHICS_EFFECT_PROPERTY_MAPPING_DIRECT: the value goes to the D2D property as it is.
    private const int MappingDirect = 1;

    // D2D1_GAUSSIANBLUR_OPTIMIZATION_BALANCED, D2D1_BORDER_MODE_HARD (the blur doesn't fade out at the input's edges).
    private const uint BlurOptimizationBalanced = 1;
    private const uint BorderModeHard = 1;

    // D2D1_COLORMATRIX_ALPHA_MODE_PREMULTIPLIED: the matrix is applied to straight colours, the result premultiplied again.
    private const uint ColorMatrixAlphaPremultiplied = 1;

    // D2D1_COMPOSITE_MODE_SOURCE_OVER: each input is drawn over the ones before it.
    private const uint CompositeSourceOver = 0;

    // D2D1_COMPOSITE_MODE_DESTINATION_IN: the first input, kept only where the second has alpha (a mask).
    private const uint CompositeDestinationIn = 3;

    // D2D1_2DAFFINETRANSFORM_INTERPOLATION_MODE_LINEAR.
    private const uint InterpolationLinear = 1;

    // CLSID_D2D1GaussianBlur, CLSID_D2D1ColorMatrix, CLSID_D2D1Composite (d2d1effects.h).
    private static readonly Guid GaussianBlurClsid = new("1FEB6D69-2FE6-4AC9-8C58-1D7F93E7A6A5");
    private static readonly Guid ColorMatrixClsid = new("921F03D6-641C-47DF-852D-B4BB6153AE11");
    private static readonly Guid CompositeClsid = new("48FC9F51-F6AC-48F1-8B58-3B28AC46F76D");

    // CLSID_D2D12DAffineTransform.
    private static readonly Guid AffineTransformClsid = new("6AA97485-6354-4CFC-908C-E4A74F62C96C");

    private static readonly Guid IUnknownIid = new("00000000-0000-0000-C000-000000000046");
    private static readonly Guid IInspectableIid = new("AF86E2E0-B12D-4C6A-9C5A-D7AA65101E90");
    private static readonly Guid IAgileObjectIid = new("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90");
    private static readonly Guid IGraphicsEffectIid = new("CB51C0CE-8FE6-4636-B202-861FAA07D8F3");
    private static readonly Guid IGraphicsEffectSourceIid = new("2D8F9DDC-4339-4EB9-9216-F9DEB75658A2");
    private static readonly Guid IGraphicsEffectD2D1InteropIid = new("2FC57384-A068-44D7-A331-30982FCF7177");
    private static readonly Guid IPropertyValueIid = new("4BD682DD-7554-40E9-9A9B-82654EDE7E62");

    // Property names in D2D index order, as Win2D names them (only used if a property is made animatable).
    // D2D1_GAUSSIANBLUR_PROP_*: STANDARD_DEVIATION = 0, OPTIMIZATION = 1, BORDER_MODE = 2.
    private static readonly string[] GaussianBlurNames = ["BlurAmount", "Optimization", "BorderMode"];

    // D2D1_COLORMATRIX_PROP_*: COLOR_MATRIX = 0 (D2D1_MATRIX_5X4_F), ALPHA_MODE = 1, CLAMP_OUTPUT = 2 (BOOL).
    private static readonly string[] ColorMatrixNames = ["ColorMatrix", "AlphaMode", "ClampOutput"];

    // D2D1_COMPOSITE_PROP_MODE = 0. The composite takes any number of inputs.
    private static readonly string[] CompositeNames = ["Mode"];

    // D2D1_2DAFFINETRANSFORM_PROP_*: INTERPOLATION_MODE = 0, BORDER_MODE = 1, TRANSFORM_MATRIX = 2 (D2D1_MATRIX_3X2_F),
    // SHARPNESS = 3.
    private static readonly string[] AffineTransformNames = ["InterpolationMode", "BorderMode", "TransformMatrix", "Sharpness"];

    private static readonly Lock Gate = new();
    private static readonly Dictionary<IntPtr, Description> Effects = [];

    // The delegates behind the vtables; static, so they live as long as the vtables do.
    private static readonly QueryInterfaceFn QueryEffectFn = QueryEffect;
    private static readonly QueryInterfaceFn QueryInteropFn = QueryInterop;
    private static readonly RefCountFn KeepAliveFn = _ => 1;
    private static readonly GetIidsFn GetIidsImpl = GetIids;
    private static readonly GetPointerFn GetNullStringFn = GetNullString;
    private static readonly GetPointerFn GetNameFn = GetName;
    private static readonly GetIntFn GetTrustLevelFn = GetTrustLevel;
    private static readonly SetPointerFn PutNameFn = (_, _) => S_OK;
    private static readonly GetGuidFn GetEffectIdFn = GetEffectId;
    private static readonly GetMappingFn GetNamedPropertyMappingFn = GetNamedPropertyMapping;
    private static readonly GetCountFn GetPropertyCountFn = GetPropertyCount;
    private static readonly GetAtFn GetPropertyFn = GetProperty;
    private static readonly GetAtFn GetSourceFn = GetSource;
    private static readonly GetCountFn GetSourceCountFn = GetSourceCount;

    // IGraphicsEffect (also answers for IUnknown, IInspectable and IGraphicsEffectSource), then IGraphicsEffectD2D1Interop.
    private static readonly IntPtr EffectVtable = Vtable(
        QueryEffectFn, KeepAliveFn, KeepAliveFn, GetIidsImpl, GetNullStringFn, GetTrustLevelFn, GetNameFn, PutNameFn);

    private static readonly IntPtr InteropVtable = Vtable(
        QueryInteropFn, KeepAliveFn, KeepAliveFn, GetEffectIdFn, GetNamedPropertyMappingFn, GetPropertyCountFn, GetPropertyFn, GetSourceFn, GetSourceCountFn);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int QueryInterfaceFn(IntPtr self, ref Guid iid, out IntPtr result);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate uint RefCountFn(IntPtr self);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetIidsFn(IntPtr self, out uint count, out IntPtr iids);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetPointerFn(IntPtr self, out IntPtr value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int SetPointerFn(IntPtr self, IntPtr value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetIntFn(IntPtr self, out int value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetGuidFn(IntPtr self, out Guid value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetMappingFn(IntPtr self, IntPtr name, out uint index, out int mapping);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetCountFn(IntPtr self, out uint count);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetAtFn(IntPtr self, uint index, out IntPtr value);

    /// <summary>
    /// A blur of <paramref name="source"/> (e.g. a <c>CompositionEffectSourceParameter</c>) by
    /// <paramref name="standardDeviation"/> pixels. Edges are hard: the blur doesn't fade out at the input's border.
    /// </summary>
    public static IGraphicsEffect GaussianBlur(IGraphicsEffectSource source, float standardDeviation) =>
        Create(GaussianBlurClsid, GaussianBlurNames, [standardDeviation, BlurOptimizationBalanced, BorderModeHard], [source]);

    /// <summary>
    /// <paramref name="source"/> through a 5 x 4 colour matrix (<see cref="Core.Services.VibrancyMatrix"/>: 20 floats in
    /// <c>D2D1_MATRIX_5X4_F</c> order), on straight colours, with the result clamped to 0..1.
    /// </summary>
    public static IGraphicsEffect ColorMatrix(IGraphicsEffectSource source, float[] matrix)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        if (matrix.Length != Core.Services.VibrancyMatrix.Length)
        {
            throw new ArgumentException("A colour matrix has 20 elements.", nameof(matrix));
        }

        return Create(ColorMatrixClsid, ColorMatrixNames, [(float[])matrix.Clone(), ColorMatrixAlphaPremultiplied, true], [source]);
    }

    /// <summary>The <paramref name="sources"/> drawn over each other in order (the first at the bottom).</summary>
    public static IGraphicsEffect Composite(params IGraphicsEffectSource[] sources)
    {
        if (sources.Length == 0)
        {
            throw new ArgumentException("A composite needs at least one input.", nameof(sources));
        }

        return Create(CompositeClsid, CompositeNames, [CompositeSourceOver], sources);
    }

    /// <summary><paramref name="source"/> kept only where <paramref name="mask"/> has alpha, scaled by that alpha.</summary>
    public static IGraphicsEffect Masked(IGraphicsEffectSource source, IGraphicsEffectSource mask) =>
        Create(CompositeClsid, CompositeNames, [CompositeDestinationIn], [source, mask]);

    /// <summary>
    /// <paramref name="source"/> through a 2D affine transform (linear sampling, hard edges), starting as the identity.
    /// The effect is called <paramref name="name"/>, so its matrix can be set per brush through the animatable property
    /// "<paramref name="name"/>.TransformMatrix" (a <c>Matrix3x2</c>).
    /// </summary>
    public static IGraphicsEffect Transform(string name, IGraphicsEffectSource source) =>
        Create(AffineTransformClsid, AffineTransformNames, [InterpolationLinear, BorderModeHard, new float[] { 1, 0, 0, 1, 0, 0 }, 0f], [source], name);

    private static IGraphicsEffect Create(Guid clsid, string[] names, object[] properties, IGraphicsEffectSource[] sources, string? name = null)
    {
        var sourcePointers = new IntPtr[sources.Length];
        for (var i = 0; i < sources.Length; i++)
        {
            sourcePointers[i] = MarshalInterface<IGraphicsEffectSource>.FromManaged(sources[i]);
        }

        // Two vtable pointers: the object as IGraphicsEffect, and right after it the same object as the interop.
        var instance = Marshal.AllocHGlobal(2 * IntPtr.Size);
        Marshal.WriteIntPtr(instance, EffectVtable);
        Marshal.WriteIntPtr(instance, IntPtr.Size, InteropVtable);
        lock (Gate)
        {
            Effects[instance] = new Description(clsid, names, properties, sourcePointers, name);
        }

        return MarshalInterface<IGraphicsEffect>.FromAbi(instance);
    }

    private static IntPtr Vtable(params Delegate[] methods)
    {
        var table = Marshal.AllocHGlobal(methods.Length * IntPtr.Size);
        for (var i = 0; i < methods.Length; i++)
        {
            Marshal.WriteIntPtr(table, i * IntPtr.Size, Marshal.GetFunctionPointerForDelegate(methods[i]));
        }

        return table;
    }

    private static int QueryEffect(IntPtr self, ref Guid iid, out IntPtr result) => Query(self, iid, out result);

    private static int QueryInterop(IntPtr self, ref Guid iid, out IntPtr result) => Query(self - IntPtr.Size, iid, out result);

    private static int Query(IntPtr instance, Guid iid, out IntPtr result)
    {
        if (iid == IUnknownIid || iid == IInspectableIid || iid == IGraphicsEffectIid || iid == IGraphicsEffectSourceIid || iid == IAgileObjectIid)
        {
            result = instance;
            return S_OK;
        }

        if (iid == IGraphicsEffectD2D1InteropIid)
        {
            result = instance + IntPtr.Size;
            return S_OK;
        }

        result = IntPtr.Zero;
        return E_NOINTERFACE;
    }

    private static int GetIids(IntPtr self, out uint count, out IntPtr iids)
    {
        count = 0;
        iids = IntPtr.Zero;
        return S_OK;
    }

    // Runtime class name and effect name: an empty string (a null HSTRING).
    private static int GetNullString(IntPtr self, out IntPtr value)
    {
        value = IntPtr.Zero;
        return S_OK;
    }

    // IGraphicsEffect.Name: how Composition addresses the effect's animatable properties ("Name.Property").
    private static int GetName(IntPtr self, out IntPtr value)
    {
        value = IntPtr.Zero;
        Description? effect;
        lock (Gate)
        {
            effect = Effects.GetValueOrDefault(self);
        }

        return effect?.Name is { Length: > 0 } name ? WindowsCreateString(name, name.Length, out value) : S_OK;
    }

    [DllImport("combase.dll", CharSet = CharSet.Unicode)]
    private static extern int WindowsCreateString(string source, int length, out IntPtr hstring);

    private static int GetTrustLevel(IntPtr self, out int value)
    {
        value = 0;
        return S_OK;
    }

    private static int GetEffectId(IntPtr self, out Guid value)
    {
        value = Find(self)?.Clsid ?? Guid.Empty;
        return value == Guid.Empty ? E_FAIL : S_OK;
    }

    private static int GetNamedPropertyMapping(IntPtr self, IntPtr name, out uint index, out int mapping)
    {
        index = 0;
        mapping = 0;
        var position = Find(self) is { } effect ? Array.IndexOf(effect.Names, Marshal.PtrToStringUni(name)) : -1;
        if (position < 0)
        {
            return E_INVALIDARG;
        }

        index = (uint)position;
        mapping = MappingDirect;
        return S_OK;
    }

    private static int GetPropertyCount(IntPtr self, out uint count)
    {
        count = (uint)(Find(self)?.Properties.Length ?? 0);
        return S_OK;
    }

    private static int GetProperty(IntPtr self, uint index, out IntPtr value)
    {
        value = IntPtr.Zero;
        if (Find(self) is not { } effect || index >= effect.Properties.Length)
        {
            return E_INVALIDARG;
        }

        try
        {
            // A boxed float, uint or bool goes out as an IReference<T>, which is also the IPropertyValue D2D wants. An
            // array is made by Windows itself (an IPropertyValue of type SingleArray), as Win2D passes vectors and matrices.
            var property = effect.Properties[index];
            var boxed = MarshalInspectable<object>.FromManaged(property is float[] array ? PropertyValue.CreateSingleArray(array) : property);
            try
            {
                return Marshal.QueryInterface(boxed, in IPropertyValueIid, out value);
            }
            finally
            {
                Marshal.Release(boxed);
            }
        }
        catch (Exception ex)
        {
            return ex.HResult != 0 ? ex.HResult : E_FAIL;
        }
    }

    private static int GetSource(IntPtr self, uint index, out IntPtr value)
    {
        value = IntPtr.Zero;
        if (Find(self) is not { } effect || index >= effect.Sources.Length)
        {
            return E_INVALIDARG;
        }

        value = effect.Sources[index];
        Marshal.AddRef(value);
        return S_OK;
    }

    private static int GetSourceCount(IntPtr self, out uint count)
    {
        count = (uint)(Find(self)?.Sources.Length ?? 0);
        return S_OK;
    }

    // The interop methods are called on the second vtable pointer.
    private static Description? Find(IntPtr interop)
    {
        lock (Gate)
        {
            return Effects.GetValueOrDefault(interop - IntPtr.Size);
        }
    }

    private sealed record Description(Guid Clsid, string[] Names, object[] Properties, IntPtr[] Sources, string? Name);
}
