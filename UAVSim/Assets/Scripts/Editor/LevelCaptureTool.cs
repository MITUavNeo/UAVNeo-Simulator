using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Renders an orthographic top-down image of a scene for review (compare a built course with its
/// layout preview). Ceilings are culled so the view looks through the glass lid and the arena roof.
/// </summary>
/// <remarks>
/// Batch mode (editor closed):
/// <code>Unity -batchmode -quit -projectPath . -executeMethod LevelCaptureTool.CaptureTopViewBatch -scene Assets/Scenes/X.unity -out X.png [-root Course] [-size 1024]</code>
/// The view frames the bounds of the renderers under the root object (default "Course"), or of
/// every renderer when the scene has no such root.
/// </remarks>
public static class LevelCaptureTool
{
    private const float height = 500;
    private const float margin = 1.05f;

    public static void CaptureTopViewBatch()
    {
        string scene = LevelCaptureTool.Option("-scene");
        string output = LevelCaptureTool.Option("-out");
        if (scene == null || output == null)
        {
            throw new ArgumentException("LevelCaptureTool: -scene PATH and -out PNG are required");
        }
        string root = LevelCaptureTool.Option("-root") ?? "Course";
        int size = int.TryParse(LevelCaptureTool.Option("-size"), out int parsed) && parsed > 0 ? parsed : 1024;
        LevelCaptureTool.CaptureTopView(scene, output, root, size);
    }

    [MenuItem("UAVNeo/Capture Top View (Current Scene)")]
    public static void CaptureCurrentScene()
    {
        string scene = EditorSceneManager.GetActiveScene().path;
        string output = Path.Combine("Logs", "review", Path.GetFileNameWithoutExtension(scene) + "_top.png");
        LevelCaptureTool.CaptureTopView(scene, output, "Course", 1024);
        EditorUtility.RevealInFinder(output);
    }

    /// <summary>
    /// Opens a scene and writes a square top-down PNG of it.
    /// </summary>
    public static void CaptureTopView(string scenePath, string outputPath, string rootName, int size)
    {
        if (EditorSceneManager.GetActiveScene().path != scenePath)
        {
            EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
        }

        GameObject root = GameObject.Find(rootName);
        Renderer[] renderers = (root != null ? root.GetComponentsInChildren<Renderer>() : Object.FindObjectsByType<Renderer>())
            .Where(renderer => renderer.enabled && renderer.gameObject.layer != LayerMask.NameToLayer("Ceiling"))
            .ToArray();
        if (renderers.Length == 0)
        {
            throw new InvalidOperationException($"LevelCaptureTool: nothing to frame in {scenePath}");
        }
        Bounds bounds = renderers[0].bounds;
        foreach (Renderer renderer in renderers)
        {
            bounds.Encapsulate(renderer.bounds);
        }

        GameObject cameraObject = new GameObject("LevelCaptureCamera");
        RenderTexture texture = new RenderTexture(size, size, 24);
        try
        {
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.orthographic = true;
            camera.orthographicSize = Mathf.Max(bounds.extents.x, bounds.extents.z) * LevelCaptureTool.margin;
            camera.transform.SetPositionAndRotation(new Vector3(bounds.center.x, LevelCaptureTool.height, bounds.center.z), Quaternion.Euler(90, 0, 0));
            camera.nearClipPlane = 1;
            camera.farClipPlane = LevelCaptureTool.height + 50;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            int ceiling = LayerMask.NameToLayer("Ceiling");
            if (ceiling >= 0)
            {
                camera.cullingMask &= ~(1 << ceiling);
            }
            camera.targetTexture = texture;
            camera.Render();

            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = texture;
            Texture2D image = new Texture2D(size, size, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, size, size), 0, 0);
            image.Apply();
            RenderTexture.active = previous;

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath)));
            File.WriteAllBytes(outputPath, image.EncodeToPNG());
            Object.DestroyImmediate(image);
            Debug.Log($"LevelCaptureTool: wrote {outputPath} ({size}x{size}, {bounds.size.x:F0} x {bounds.size.z:F0} m)");
        }
        finally
        {
            Object.DestroyImmediate(cameraObject);
            texture.Release();
            Object.DestroyImmediate(texture);
        }
    }

    private static string Option(string name)
    {
        string[] args = Environment.GetCommandLineArgs();
        int index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }
}
