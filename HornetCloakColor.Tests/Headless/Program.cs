using HornetCloakColor.Client;
using HornetCloakColor.Shared;
using System.Diagnostics;
using System.Reflection;
using UnityEngine;

namespace UnityEngine.Rendering
{
    class GraphicsSettings
    {
        public static object? defaultRenderPipeline => null;
    }

    struct ScriptableRenderContext
    {
    }

    class RenderPipelineManager
    {
        public static Action<ScriptableRenderContext, Camera>? beginCameraRendering;
    }
}

namespace UnityEngine
{
    class Object
    {
        static int seq;
        int id = ++seq;
        public string name = "Knight";
        public int GetInstanceID() => id;
        public static void Destroy(Object o)
        {
        }

        public static implicit operator bool (Object? obj) => obj != null;
    }

    class Transform : Object
    {
        public Transform? parent;
        public Transform? label;
        public Transform? Find(string child) => label?.name == child ? label : null;
        public int childCount => 0;

        public Transform GetChild(int i) => this;
        public bool IsChildOf(Transform other) =>
            ReferenceEquals(this, other) || (parent?.IsChildOf(other) ?? false);
        public T? GetComponent<T>()
            where T : class => null;
        public T? GetComponentInParent<T>()
            where T : class => null;
        public void GetComponentsInChildren(bool active, List<MeshRenderer> list)
        {
            Counters.scans++;
            list.Clear();
            list.AddRange(Program.meshes);
        }
    }

    class GameObject : Object
    {
        public T? GetComponent<T>()
            where T : class => null;
        public T AddComponent<T>()
            where T : new() => new();
    }

    class MonoBehaviour : Object
    {
        public Transform transform = new();
        protected void GetComponentsInChildren(bool active, List<MeshRenderer> list) => transform.GetComponentsInChildren(active, list);
    }

    class DefaultExecutionOrder : Attribute
    {
        public DefaultExecutionOrder(int p)
        {
        }
    }

    class DisallowMultipleComponent : Attribute
    {
    }

    class Time
    {
        public static int frameCount;
    }

    class Camera : Object
    {
        public static Action<Camera>? onPreRender;
        public bool enabled = true;
        public static Camera? main => null;
    }

    class Texture : Object
    {
        public bool mask = true;
    }

    class Texture2D : Texture
    {
    }

    class MeshRenderer : Object
    {
        public Transform transform = new();
        public Material sharedMaterial = new();
    }

    class Material : Object
    {
        public Texture mainTexture = new();
        public object shader = new();
        public int color;
        public Material()
        {
        }

        public Material(Material src)
        {
            Counters.clones++;
            mainTexture = src.mainTexture;
            shader = src.shader;
        }

        public bool HasProperty(int id)
        {
            Counters.properties++;
            return true;
        }

        public void SetFloat(int k, float v)
        {
        }

        public void SetTexture(int k, Texture t)
        {
        }
    }

    class MeshFilter
    {
        public Mesh sharedMesh = new();
    }

    class Mesh
    {
        public int vertexCount => 1;
        public int[] colors => Array.Empty<int>();
    }

    class Mathf
    {
        public static int Max(int x, int y) => Math.Max(x, y);
        public static bool Approximately(float x, float y) => Math.Abs(x - y) < 1e-6;
        public static float Clamp(float f, float l, float h) => Math.Clamp(f, l, h);
    }
}

class Definition
{
    public Material materialInst = new();
}

class tk2dBaseSprite : UnityEngine.Object
{
    public Definition CurrentSprite = new();
    public int color;
    public Transform Collection = new();
    public T? GetComponent<T>()
        where T : class => null;
}

class CloakDebugConfig
{
    public static int HeroMeshRescanIntervalFrames => 4;
}

class CloakSceneScanner
{
    public static MeshRenderer? detached;
    public static void EnrollDetached(MeshRenderer m) => detached = m;
    public static void EnsureCreated()
    {
    }

    public static void ReleaseEligibleUnderTransform(Transform t)
    {
    }
}

class CloakShaderManager
{
    public static object Shader = new();
    public const int MainTexId = 1, StrengthId = 2, CloakMaskTexId = 3, TargetHueId = 4, TargetSatId = 5, TargetValId = 6;
}

class HornetCloakColorPlugin
{
    public static HornetCloakColorPlugin? Instance => null;
    public dynamic ColorConfig => null!;
}

static class Ext
{
    public static int ToUnityColor(this CloakColor c) => 0;
}

class MaskCache
{
    static Texture2D tex = new();
    public static bool TryGetMaskForMainTexture(Texture t, string? c, out Texture2D mask, string n)
    {
        Counters.lookup++;
        mask = tex;
        return t.mask;
    }

    public static bool IsMaskConfirmedAbsentForBinding(Texture t, string? c, string n)
    {
        Counters.absent++;
        return !t.mask;
    }

    public static int GetStableMaskPoolKey(Texture2D? mask) => 1;
}

class CloakMaskManager : MaskCache
{
}

class Counters
{
    public static long scans, properties, lookup, absent, clones;
}

class Program
{
    public static MeshRenderer[] meshes = Enumerable.Range(0, 64).Select(i => new MeshRenderer()).ToArray();
    static void Main()
    {
        var owner = new CloakRecolor();
        var t = typeof(CloakRecolor);
        var late = t.GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic)!.CreateDelegate<Action>(owner);
        var pre = t.GetMethod("RunPreDrawTintPass", BindingFlags.Static | BindingFlags.NonPublic)!.CreateDelegate<Action>();
        t.GetMethod("OnEnable", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(owner, null);
        var src = new Material();
        var alt = new Material();
        var miss = new Material();
        miss.mainTexture.mask = false;
        var color = new CloakColor(200, 80, 70);
        foreach (string scenario in new[]
        {
            "stable",
            "mixed",
            "swap"
        }

        )
        {
            for (int i = 0; i < 64; i++)
                meshes[i].sharedMaterial = scenario == "mixed" && i >= 32 ? miss : src;
#if BASELINE
            owner.Configure(color, true, 1f);
#else
            t.GetMethod("Configure", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(owner, new object[] { new CloakAppearance(color, 1) });
#endif
            void Run(int n)
            {
                for (int i = 0; i < n; i++)
                {
                    Time.frameCount++;
                    if (scenario == "swap")
                        for (int j = 0; j < 8; j++)
                            meshes[j].sharedMaterial = (i & 1) == 0 ? alt : src;
                    late();
                    pre();
                }
            }

            Run(3000);
            for (int rep = 0; rep < 9; rep++)
            {
                Counters.scans = Counters.lookup = Counters.absent = Counters.clones = Counters.properties = 0;
                var g = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                Run(10000);
                var ns = Stopwatch.GetElapsedTime(start).TotalNanoseconds / 10000;
                long bytes = GC.GetAllocatedBytesForCurrentThread() - g;
                Console.WriteLine($"{scenario} {ns:F1} {bytes} {Counters.scans} {Counters.properties} {Counters.lookup} {Counters.absent} {Counters.clones}");
            }

            for (int j = 0; j < 64; j++)
                if ((meshes[j].sharedMaterial.shader == CloakShaderManager.Shader) != (scenario != "mixed" || j < 32))
                    throw new Exception("binding");
        }

#if !BASELINE
        // A late-created SSMP label and its submesh must leave the tint registry.
        var label = meshes[0].transform;
        label.name = "Username";
        owner.transform.label = label;
        meshes[1].transform.parent = label;
        for (int i = 0; i < 4; i++) late();
        if (meshes[0].sharedMaterial.shader == CloakShaderManager.Shader ||
            meshes[1].sharedMaterial.shader == CloakShaderManager.Shader ||
            meshes[2].sharedMaterial.shader != CloakShaderManager.Shader)
            throw new Exception("username subtree tinted or unrelated renderer lost tint");
        owner.transform.label = null;
        meshes[1].transform.parent = null;
        label.name = "Knight";
        for (int i = 0; i < 4; i++) late();
        if (meshes[0].sharedMaterial.shader != CloakShaderManager.Shader ||
            meshes[1].sharedMaterial.shader != CloakShaderManager.Shader)
            throw new Exception("released username meshes were not re-enrolled");
        t.GetMethod("OnDisable", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(owner, null);
        if (meshes.Any(m => m.sharedMaterial.shader == CloakShaderManager.Shader))
            throw new Exception("disabled body kept its clone");
        var a = new CloakRendererRegistry();
        var b = new CloakRendererRegistry();
        var r = new MeshRenderer();
        var original = r.sharedMaterial;
        a.Configure(new(color, 1));
        a.Register(r);
        a.ApplyAll();
        if (original == r.sharedMaterial)
            throw new Exception();
        b.Register(r);
        b.ApplyAll();
        if (original != r.sharedMaterial || a.Owns(r))
            throw new Exception("handoff");
        b.Configure(new(color, 1));
        b.ApplyAll();
        b.BeginScan();
        b.EndScan();
        if (original != r.sharedMaterial)
            throw new Exception("release");
        b.Register(r);
        b.ApplyAll();
        r.sharedMaterial = alt;
        b.Dispose();
        if (r.sharedMaterial != alt)
            throw new Exception("external replacement");
        a.Dispose();
        if (CloakSceneScanner.detached != r)
            throw new Exception("detached renderer was not offered to scanner");
        var oldOwner = new CloakRendererRegistry();
        var next = new CloakRendererRegistry();
        var sprite = new tk2dBaseSprite();
        sprite.CurrentSprite.materialInst = original;
        r.sharedMaterial = original;
        oldOwner.Configure(new(color, 1));
        oldOwner.Register(r, sprite);
        var oldClone = r.sharedMaterial;
        next.Configure(new(color, 1));
        next.Register(r, sprite);
        oldOwner.Dispose();
        if (r.sharedMaterial == original || r.sharedMaterial == oldClone)
            throw new Exception("owner clone isolation");
        original.mainTexture = new Texture();
        next.ApplyAll();
        if (r.sharedMaterial.mainTexture != original.mainTexture)
            throw new Exception("skin change");
        var lookups = Counters.lookup;
        sprite.Collection = new Transform();
        next.ApplyAll();
        if (Counters.lookup == lookups)
            throw new Exception("collection invalidation");
        lookups = Counters.lookup;
        CloakRendererRegistry.InvalidateAll();
        next.ApplyAll();
        if (Counters.lookup == lookups)
            throw new Exception("revision invalidation");
        original.mainTexture = null!;
        next.ApplyAll();
        if (r.sharedMaterial != original)
            throw new Exception("cleared texture");
        original.mainTexture = new Texture();
        next.ApplyAll();
        var copied = new MeshRenderer
        {
            sharedMaterial = new Material(r.sharedMaterial)
        };
        var vanilla = new CloakRendererRegistry();
        vanilla.Register(copied, sprite);
        if (copied.sharedMaterial != original)
            throw new Exception("SSMP copied tinted hero");
        vanilla.Dispose();
        next.Dispose();
        if (r.sharedMaterial != original)
            throw new Exception("restore after transfer");
#endif
    }
}
