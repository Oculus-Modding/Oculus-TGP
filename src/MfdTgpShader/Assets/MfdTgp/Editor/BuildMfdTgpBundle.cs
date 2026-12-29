using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

public static class BuildMfdTgpBundle
{
    private static readonly string[] ShaderPaths =
    {
        "Assets/MfdTgp/FlirComposite.shader",
        "Assets/MfdTgp/ThermalMask.shader",
        "Assets/MfdTgp/Meter.shader",
        "Assets/MfdTgp/DepthCopy.shader",
        "Assets/MfdTgp/DepthPrefill.shader",
        "Assets/MfdTgp/ThermalPlume.shader",
        "Assets/MfdTgp/UvIslandProbe.shader",
        "Assets/MfdTgp/ThermalMaskBlur.shader"
    };

    [MenuItem("Tools/MFD TGP/Build Shader Bundle (D3D11)")]
    public static void BuildD3D11()
    {
        Build(new[] { GraphicsDeviceType.Direct3D11 }, "Build", "D3D11");
    }

    [MenuItem("Tools/MFD TGP/Build Shader Bundle (Vulkan)")]
    public static void BuildVulkan()
    {
        Build(new[] { GraphicsDeviceType.Vulkan }, "Build-Vulkan", "Vulkan");
    }

    public static void Build()
    {
        BuildD3D11();
    }

    private static void Build(GraphicsDeviceType[] graphicsApis, string outputFolder, string label)
    {
        foreach (string path in ShaderPaths)
        {
            AssetImporter importer = AssetImporter.GetAtPath(path);
            if (importer == null)
            {
                Debug.LogError("MFD TGP: missing shader asset at " + path);
                continue;
            }

            importer.assetBundleName = "mfdtgp";
            importer.assetBundleVariant = string.Empty;
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        BuildTarget target = BuildTarget.StandaloneWindows64;
        bool previousUseDefault = PlayerSettings.GetUseDefaultGraphicsAPIs(target);
        GraphicsDeviceType[] previousApis = PlayerSettings.GetGraphicsAPIs(target);
        try
        {
            PlayerSettings.SetUseDefaultGraphicsAPIs(target, false);
            PlayerSettings.SetGraphicsAPIs(target, graphicsApis);

            string outputDirectory = Path.GetFullPath(Path.Combine(Application.dataPath, "..", outputFolder));
            Directory.CreateDirectory(outputDirectory);

            AssetBundleManifest manifest = BuildPipeline.BuildAssetBundles(
                outputDirectory,
                BuildAssetBundleOptions.ChunkBasedCompression |
                BuildAssetBundleOptions.ForceRebuildAssetBundle,
                target);
            if (manifest == null)
            {
                Debug.LogError("MFD TGP: " + label + " shader bundle build failed.");
                return;
            }

            Debug.Log("MFD TGP: " + label + " shader bundle built at " + outputDirectory);
        }
        finally
        {
            PlayerSettings.SetGraphicsAPIs(target, previousApis);
            PlayerSettings.SetUseDefaultGraphicsAPIs(target, previousUseDefault);
        }
    }
}
