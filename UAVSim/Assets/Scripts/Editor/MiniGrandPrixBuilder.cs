using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Builds the Mini Grand Prix (Fall 2026) exploration and autograder scenes from the shared course
/// layout (schema racecar-course/1, the same file RacecarSim builds its version from). Sizes come
/// from the layout's "uav" block; positions are in cells, so only the cell size differs between sims.
/// </summary>
/// <remarks>
/// Ported from RacecarSim's Assets/Scripts/Editor/CourseBuilder.cs so both sims build the course
/// the same way: mitered wall meshes, block faces and moving-wall ends trimmed to the wall faces they
/// meet, and layered ground lines with no coplanar tops. The baked scenes and mesh asset are the
/// source of truth afterwards. Re-run only when the layout changes: a rebuild replaces everything in
/// both scenes except the Sun and the Arena, so hand edits to the course are lost.
/// </remarks>
public static class MiniGrandPrixBuilder
{
    private const string layoutPath = "Assets/Scenes/Final_Challenge/MiniGrandPrix_Fall2026/MGP2026Fa.layout.json";
    private const string templateScenePath = "Assets/Scenes/_Templates/DroneArenaTemplate.unity";
    private const string levelManagerPrefabPath = "Assets/Prefabs/Shared/LevelManager.prefab";
    private const string autograderLevelManagerPrefabPath = "Assets/Prefabs/Shared/LevelManagerAutograder.prefab";
    private const string startPrefabPath = "Assets/Prefabs/KeyPoints/StartPoint.prefab";
    private const string stoplightPrefabPath = "Assets/Prefabs/Obstacles/Stoplight.prefab";
    private const string wallMaterialPath = "Assets/Materials/Arena/ArenaWall.mat";
    private const string glassMaterialPath = "Assets/Materials/Arena/VentGlass.mat";
    private const string movingWallMaterialPath = "Assets/Materials/FlatTexture/YellowFlat.mat";
    private const string markerMaterialPath = "Assets/Materials/AutograderParkZone.mat";
    private static readonly string[] keptPrefabs = { "Assets/Prefabs/Shared/Sun.prefab", "Assets/Prefabs/Shared/Arena.prefab" };

    private static readonly Dictionary<string, string> lineMaterialPaths = new Dictionary<string, string>
    {
        { "blue", "Assets/Materials/FlatTexture/BlueFlat.mat" },
        { "green", "Assets/Materials/FlatTexture/GreenFlat.mat" },
        { "red", "Assets/Materials/FlatTexture/RedFlat.mat" },
    };

    /// <summary>
    /// Stoplight.Signal index per layout signal. The prefab shows the UAV Lab B colors
    /// (stop red, left orange, straight green, right blue), not the racecar colors.
    /// </summary>
    private static readonly Dictionary<string, int> signalIndices = new Dictionary<string, int>
    {
        { "stop", (int)Stoplight.Signal.Stop },
        { "left", (int)Stoplight.Signal.Left },
        { "straight", (int)Stoplight.Signal.Straight },
        { "right", (int)Stoplight.Signal.Right },
    };

    private const float epsilon = 1e-3f;
    private const float maxMiter = 3;

    /// <summary>
    /// The depth of the pilot-visible gate and finish curtains (UI layer, hidden from the drone's cameras).
    /// </summary>
    private const float markerDepth = 0.1f;

    [MenuItem("UAVNeo/Build Mini Grand Prix (Fall 2026)")]
    public static void BuildFromMenu()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
        {
            return;
        }
        MiniGrandPrixBuilder.Build(MiniGrandPrixBuilder.layoutPath);
    }

    /// <summary>
    /// Batch-mode entry point:
    /// <code>Unity -batchmode -quit -projectPath . -executeMethod MiniGrandPrixBuilder.BuildFromCommandLine [-courseLayout PATH]</code>
    /// </summary>
    public static void BuildFromCommandLine()
    {
        string[] args = Environment.GetCommandLineArgs();
        int index = Array.IndexOf(args, "-courseLayout");
        MiniGrandPrixBuilder.Build(index >= 0 && index + 1 < args.Length ? args[index + 1] : MiniGrandPrixBuilder.layoutPath);
    }

    /// <summary>
    /// Builds the exploration scene and, when the layout lists autograder tasks, the autograder scene.
    /// </summary>
    public static void Build(string layoutPath)
    {
        Course course = new Course(Json.Parse(File.ReadAllText(layoutPath)));
        string scenePath = course.Uav["scene"].AsString();
        string meshPath = $"{Path.GetDirectoryName(scenePath).Replace('\\', '/')}/{Path.GetFileNameWithoutExtension(scenePath)}Meshes.asset";
        Dictionary<string, Mesh> meshes = MiniGrandPrixBuilder.SaveMeshes(course, meshPath);

        List<string> scenes = new List<string> { scenePath };
        MiniGrandPrixBuilder.BuildScene(course, meshes, scenePath, false);
        if (course.Layout["autograder"]["tasks"].Count > 0)
        {
            string autograderPath = course.Uav["autograderScene"].AsString();
            MiniGrandPrixBuilder.BuildScene(course, meshes, autograderPath, true);
            scenes.Add(autograderPath);
        }

        foreach (string scene in scenes)
        {
            if (!EditorBuildSettings.scenes.Any(entry => entry.path == scene))
            {
                EditorBuildSettings.scenes = EditorBuildSettings.scenes.Append(new EditorBuildSettingsScene(scene, true)).ToArray();
            }
        }
        AssetDatabase.SaveAssets();
        Debug.Log($"MiniGrandPrixBuilder: {course.Layout["name"].AsString()} built ({string.Join(", ", scenes)})");
    }

    #region Scene
    private static void BuildScene(Course course, Dictionary<string, Mesh> meshes, string scenePath, bool autograder)
    {
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath) == null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(scenePath));
            AssetDatabase.Refresh();
            if (!AssetDatabase.CopyAsset(MiniGrandPrixBuilder.templateScenePath, scenePath))
            {
                throw new IOException($"MiniGrandPrixBuilder: could not copy the arena template to {scenePath}");
            }
        }

        UnityEngine.SceneManagement.Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (!MiniGrandPrixBuilder.keptPrefabs.Contains(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(root)))
            {
                Object.DestroyImmediate(root);
            }
        }
        // The arena's centre landing pad has no role on this course (owner feedback): turn it off here only,
        // since the Arena prefab is shared with the labs
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            Transform pad = root.transform.Find("LandingPad");
            if (pad != null)
            {
                pad.gameObject.SetActive(false);
            }
        }

        GameObject course3d = new GameObject("Course");
        MiniGrandPrixBuilder.AddWalls(course, meshes, MiniGrandPrixBuilder.Child(course3d, "Walls"));
        MiniGrandPrixBuilder.AddBlocks(course, MiniGrandPrixBuilder.Child(course3d, "Blocks"));
        MiniGrandPrixBuilder.AddMovingWalls(course, MiniGrandPrixBuilder.Child(course3d, "Moving Walls"));
        MiniGrandPrixBuilder.AddLines(course, MiniGrandPrixBuilder.Child(course3d, "Lines"));
        MiniGrandPrixBuilder.AddCeiling(course, course3d);
        MiniGrandPrixBuilder.AddStoplights(course, MiniGrandPrixBuilder.Child(course3d, "Stoplights"));

        // Overhead-map feed: scans the scene's line strips at Awake (as in the Lab C/E tiers)
        new GameObject("CourseMapLines").AddComponent<MapLineCourse>();

        string managerPath = autograder ? MiniGrandPrixBuilder.autograderLevelManagerPrefabPath : MiniGrandPrixBuilder.levelManagerPrefabPath;
        GameObject levelManager = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(managerPath), scene);
        levelManager.name = "LevelManager";
        MiniGrandPrixBuilder.AddKeyPoints(course, new GameObject("KeyPoints"), levelManager, autograder);
        MiniGrandPrixBuilder.AddCameras(course, levelManager);

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
    }

    private static GameObject Child(GameObject parent, string name)
    {
        GameObject child = new GameObject(name);
        child.transform.SetParent(parent.transform, false);
        return child;
    }

    private static GameObject Box(GameObject parent, string name, Vector3 center, Vector3 size, float yaw, string materialPath, bool resets)
    {
        GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.name = name;
        box.transform.SetParent(parent.transform, false);
        box.transform.SetPositionAndRotation(center, Quaternion.Euler(0, yaw, 0));
        box.transform.localScale = size;
        if (materialPath != null)
        {
            box.GetComponent<MeshRenderer>().sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
        }
        if (resets)
        {
            box.GetComponent<BoxCollider>().isTrigger = true;
            box.AddComponent<ResetOnCollide>();
        }
        return box;
    }
    #endregion

    #region Course pieces
    private static void AddWalls(Course course, Dictionary<string, Mesh> meshes, GameObject parent)
    {
        Material material = AssetDatabase.LoadAssetAtPath<Material>(MiniGrandPrixBuilder.wallMaterialPath);
        foreach (Course.Run run in course.Walls)
        {
            GameObject wall = MiniGrandPrixBuilder.Child(parent, run.Id);
            wall.AddComponent<MeshFilter>().sharedMesh = meshes[$"Wall {run.Id}"];
            wall.AddComponent<MeshRenderer>().sharedMaterial = material;

            // One trigger per segment, reaching half a thickness past each joined end so the joins have no gap
            int count = run.Closed ? run.Points.Length : run.Points.Length - 1;
            for (int i = 0; i < count; i++)
            {
                Vector2 a = run.Points[i];
                Vector2 b = run.Points[(i + 1) % run.Points.Length];
                bool joinedA = run.Closed || i > 0;
                bool joinedB = run.Closed || i < count - 1;
                Vector2 direction = (b - a).normalized;
                a -= direction * (joinedA ? course.WallThickness / 2 : 0);
                b += direction * (joinedB ? course.WallThickness / 2 : 0);
                GameObject collider = MiniGrandPrixBuilder.Child(wall, $"Collider {i}");
                collider.transform.SetPositionAndRotation(
                    course.World((a + b) / 2, course.WallHeight / 2),
                    Quaternion.Euler(0, MiniGrandPrixBuilder.Yaw(direction), 0));
                BoxCollider box = collider.AddComponent<BoxCollider>();
                box.isTrigger = true;
                box.size = new Vector3(course.WallThickness, course.WallHeight, (b - a).magnitude);
                collider.AddComponent<ResetOnCollide>();
            }
        }
    }

    private static void AddBlocks(Course course, GameObject parent)
    {
        foreach (Json block in course.Layout["blocks"].Items)
        {
            Vector2 min = course.Point(block["min"]);
            Vector2 max = course.Point(block["max"]);
            // A face on a wall line stops at the wall face
            float half = course.WallThickness / 2;
            foreach ((Vector2 a, Vector2 b) in course.WallSegments())
            {
                if (Mathf.Abs(a.x - b.x) < MiniGrandPrixBuilder.epsilon && MiniGrandPrixBuilder.Overlaps(a.y, b.y, min.y, max.y))
                {
                    if (Mathf.Abs(a.x - max.x) < MiniGrandPrixBuilder.epsilon) { max.x -= half; }
                    if (Mathf.Abs(a.x - min.x) < MiniGrandPrixBuilder.epsilon) { min.x += half; }
                }
                if (Mathf.Abs(a.y - b.y) < MiniGrandPrixBuilder.epsilon && MiniGrandPrixBuilder.Overlaps(a.x, b.x, min.x, max.x))
                {
                    if (Mathf.Abs(a.y - max.y) < MiniGrandPrixBuilder.epsilon) { max.y -= half; }
                    if (Mathf.Abs(a.y - min.y) < MiniGrandPrixBuilder.epsilon) { min.y += half; }
                }
            }
            Vector2 size = max - min;
            MiniGrandPrixBuilder.Box(parent, block["id"].AsString(), course.World((min + max) / 2, course.WallHeight / 2),
                new Vector3(size.x, course.WallHeight, size.y), 0, MiniGrandPrixBuilder.wallMaterialPath, true);
        }
    }

    private static void AddMovingWalls(Course course, GameObject parent)
    {
        Vector3 direction = course.Uav["movingWallDirection"].AsString() == "up" ? Vector3.up : Vector3.down;
        float distance = course.Meters(course.Uav["movingWallSink_m"]);
        foreach (Json moving in course.Layout["movingWalls"].Items)
        {
            (Vector2 a, Vector2 b) = course.TrimToWalls(course.Point(moving["from"]), course.Point(moving["to"]));
            GameObject wall = MiniGrandPrixBuilder.Box(parent, moving["id"].AsString(), course.World((a + b) / 2, course.WallHeight / 2),
                new Vector3(course.WallThickness, course.WallHeight, (b - a).magnitude), MiniGrandPrixBuilder.Yaw((b - a).normalized),
                MiniGrandPrixBuilder.movingWallMaterialPath, true);

            Json motion = moving["motion"];
            float hold = motion["hold_s"].AsFloat();
            SerializedObject gate = new SerializedObject(wall.AddComponent<MovingGate>());
            gate.FindProperty("moveDistance").floatValue = distance;
            gate.FindProperty("moveSpeed").floatValue = distance / motion["move_s"].AsFloat();
            gate.FindProperty("holdTime").floatValue = hold;
            gate.FindProperty("direction").vector3Value = direction;
            // The cycle opens with a hold while blocking: hold, sink, hold, rise
            gate.FindProperty("startDelay").floatValue = hold + motion["phase_s"].AsFloat();
            gate.ApplyModifiedPropertiesWithoutUndo();
        }
    }

    /// <summary>
    /// Ground lines in the UAV line style (Labs C/E): one flat cube strip per segment plus a flat
    /// disc at every bend. Heights are stacked so no two tops are coplanar where pieces overlap:
    /// main strip, main disc, branch strip, branch disc, from the top down. Cube strips are what
    /// MapLineCourse scans for, so the overhead map draws the lines.
    /// </summary>
    private static void AddLines(Course course, GameObject parent)
    {
        foreach (Course.Run line in course.Lines)
        {
            Material material = AssetDatabase.LoadAssetAtPath<Material>(MiniGrandPrixBuilder.lineMaterialPaths[line.Color]);
            float strip = course.LineThickness - 2 * line.Layer * course.LineLayerStep;
            float disc = strip - course.LineLayerStep / 2;
            GameObject group = MiniGrandPrixBuilder.Child(parent, line.Id);

            int n = line.Points.Length;
            int segments = line.Closed ? n : n - 1;
            for (int i = 0; i < segments; i++)
            {
                Vector2 a = line.Points[i];
                Vector2 b = line.Points[(i + 1) % n];
                GameObject segment = MiniGrandPrixBuilder.Box(group, $"Line {i}", course.World((a + b) / 2, strip / 2),
                    new Vector3(course.LineWidth, strip, (b - a).magnitude), MiniGrandPrixBuilder.Yaw((b - a).normalized), null, false);
                Object.DestroyImmediate(segment.GetComponent<BoxCollider>());
                MiniGrandPrixBuilder.Flat(segment, material);
            }

            for (int i = 0; i < n; i++)
            {
                if (!line.Closed && (i == 0 || i == n - 1))
                {
                    continue;
                }
                GameObject joint = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                joint.name = $"Joint {i}";
                joint.transform.SetParent(group.transform, false);
                joint.transform.position = course.World(line.Points[i], disc / 2);
                // The cylinder mesh is 2 units tall
                joint.transform.localScale = new Vector3(course.LineWidth, disc / 2, course.LineWidth);
                Object.DestroyImmediate(joint.GetComponent<Collider>());
                MiniGrandPrixBuilder.Flat(joint, material);
            }
        }
    }

    private static void Flat(GameObject piece, Material material)
    {
        MeshRenderer renderer = piece.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    /// <summary>
    /// The transparent glass lid over the whole course (the Lab B vent standard), on the Ceiling
    /// layer so it can be hidden in the Scene view. Solid, like Lab B's VentCeiling.
    /// </summary>
    private static void AddCeiling(Course course, GameObject parent)
    {
        float thickness = course.Meters(course.Uav["ceilingThickness_m"]);
        float bottom = course.Meters(course.Uav["ceilingBottom_m"]);
        Vector2 span = course.Size * course.Unit + Vector2.one * course.WallThickness;
        GameObject ceiling = MiniGrandPrixBuilder.Box(parent, "Ceiling", course.World(Vector2.zero, bottom + thickness / 2),
            new Vector3(span.x, thickness, span.y), 0, MiniGrandPrixBuilder.glassMaterialPath, false);
        ceiling.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        int layer = LayerMask.NameToLayer("Ceiling");
        if (layer >= 0)
        {
            ceiling.layer = layer;
        }
    }

    private static void AddStoplights(Course course, GameObject parent)
    {
        float center = course.Meters(course.Uav["stoplightCenter_m"]);
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(MiniGrandPrixBuilder.stoplightPrefabPath);
        foreach (Json light in course.Layout["stoplights"].Items)
        {
            string signal = light["signal"].AsString();
            Json cell = light["cell"];
            GameObject stoplight = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent.scene);
            stoplight.name = $"Stoplight_{cell[0].AsInt()}_{cell[1].AsInt()}_{signal}";
            stoplight.transform.SetParent(parent.transform, false);
            stoplight.transform.position = course.World(course.Point(cell), center);

            SerializedObject serialized = new SerializedObject(stoplight.GetComponent<Stoplight>());
            int index = MiniGrandPrixBuilder.signalIndices[signal];
            serialized.FindProperty("signalIndex").intValue = index;
            serialized.ApplyModifiedPropertiesWithoutUndo();

            // Show the signal color in the editor too (Stoplight.Start re-applies it at runtime)
            Renderer face = (Renderer)serialized.FindProperty("faceRenderer").objectReferenceValue;
            SerializedProperty materials = serialized.FindProperty("signalMaterials");
            if (face != null && index < materials.arraySize)
            {
                face.sharedMaterial = (Material)materials.GetArrayElementAtIndex(index).objectReferenceValue;
            }
        }
    }

    private static void AddKeyPoints(Course course, GameObject parent, GameObject levelManager, bool autograder)
    {
        float height = course.Meters(course.Uav["keyPointHeight_m"]);
        float depth = course.Meters(course.Uav["keyPointDepth_m"]);
        int uiLayer = LayerMask.NameToLayer("UI");

        // A later two-drone race spawns the second drone at car 2's start (offsets are world-space)
        Json[] spawns = course.Layout["spawns"].Items.OrderBy(spawn => spawn["car"].AsInt()).ToArray();
        if (spawns.Length > 1)
        {
            SerializedObject manager = new SerializedObject(levelManager.GetComponent<LevelManager>());
            SerializedProperty offsets = manager.FindProperty("twoDroneSpawnOffsets");
            offsets.arraySize = 2;
            offsets.GetArrayElementAtIndex(0).vector3Value = Vector3.zero;
            offsets.GetArrayElementAtIndex(1).vector3Value =
                course.World(course.Point(spawns[1]["at"]), 0) - course.World(course.Point(spawns[0]["at"]), 0);
            manager.ApplyModifiedPropertiesWithoutUndo();
        }

        Dictionary<(string, int), (Vector3 Center, Quaternion Rotation, float Width, bool OneWay)> lines =
            new Dictionary<(string, int), (Vector3, Quaternion, float, bool)>();
        foreach (Json key in course.Layout["keyPoints"].Items)
        {
            string type = key["type"].AsString();
            int index = key["index"].AsInt();
            Quaternion rotation = Quaternion.Euler(0, key["heading_deg"].AsFloat(), 0);
            if (type == "start")
            {
                GameObject start = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(MiniGrandPrixBuilder.startPrefabPath), parent.scene);
                start.name = "Start";
                start.transform.SetParent(parent.transform, false);
                // Spawn and reset poses sit at the standard spawn height, as the labs' default start does:
                // at floor level the drone's colliders sink into the floor and it flips on entry
                start.transform.SetPositionAndRotation(course.World(course.Point(key["at"]), 0) + Vector3.up * LevelManager.defaultSpawnHeight, rotation);
                continue;
            }

            (Vector2 a, Vector2 b) = course.TrimToWalls(course.Point(key["from"]), course.Point(key["to"]));
            Vector3 center = course.World((a + b) / 2, 0);
            float width = (b - a).magnitude;
            bool oneWay = !key["oneWay"].IsNull && key["oneWay"].AsBool();
            lines[(type, index)] = (center, rotation, width, oneWay);

            // The key point is also the reset pose (at spawn height, facing along the course). UI layer:
            // the depth camera's raycasts and the CV cameras ignore it, like all grader geometry.
            GameObject keyPoint = new GameObject(type == "checkpoint" ? $"Checkpoint {index}" : "Finish");
            keyPoint.layer = uiLayer;
            keyPoint.transform.SetParent(parent.transform, false);
            keyPoint.transform.SetPositionAndRotation(center + Vector3.up * LevelManager.defaultSpawnHeight, rotation);
            BoxCollider trigger = keyPoint.AddComponent<BoxCollider>();
            trigger.isTrigger = true;
            trigger.center = new Vector3(0, height / 2 - LevelManager.defaultSpawnHeight, 0); // still floor to 14 m
            trigger.size = new Vector3(width, height, depth);
            SerializedObject serialized = new SerializedObject(keyPoint.AddComponent<KeyPoint>());
            serialized.FindProperty("type").enumValueIndex =
                (int)(type == "checkpoint" ? KeyPoint.KeyPointType.Checkpoint : KeyPoint.KeyPointType.Finish);
            serialized.FindProperty("checkpointIndex").intValue = index;
            serialized.FindProperty("oneWay").boolValue = oneWay;
            serialized.ApplyModifiedPropertiesWithoutUndo();

            // Pilot-visible curtain: the main camera renders the UI layer, the drone's CV cameras cull it
            GameObject marker = MiniGrandPrixBuilder.Box(keyPoint, "Marker", center + Vector3.up * height / 2,
                new Vector3(width, height, MiniGrandPrixBuilder.markerDepth), key["heading_deg"].AsFloat(), MiniGrandPrixBuilder.markerMaterialPath, false);
            Object.DestroyImmediate(marker.GetComponent<BoxCollider>());
            marker.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            marker.layer = uiLayer;
        }

        if (!autograder)
        {
            return;
        }
        // Graded in order under the manager: the gate, then the finish
        AutograderManager autograderManager = levelManager.GetComponentInChildren<AutograderManager>();
        foreach (Json task in course.Layout["autograder"]["tasks"].Items)
        {
            string type = task["keyPoint"].AsString();
            int index = task["index"].AsInt();
            (Vector3 center, Quaternion rotation, float width, bool oneWay) = lines[(type, index)];
            GameObject line = new GameObject(type == "checkpoint" ? $"Task Checkpoint {index}" : "Task Finish");
            line.layer = uiLayer;
            line.transform.SetParent(autograderManager.transform, false);
            line.transform.SetPositionAndRotation(center, rotation);
            BoxCollider trigger = line.AddComponent<BoxCollider>();
            trigger.isTrigger = true;
            trigger.center = new Vector3(0, height / 2, 0);
            trigger.size = new Vector3(width, height, depth);
            SerializedObject destination = new SerializedObject(line.AddComponent<DestinationPoint>());
            destination.FindProperty("points").floatValue = task["points"].AsFloat();
            destination.FindProperty("oneWay").boolValue = oneWay;
            destination.ApplyModifiedPropertiesWithoutUndo();
        }
    }

    /// <summary>
    /// The layout's race cameras as disabled LevelManager children (LevelManager uses them only in a
    /// race). They cull the Ceiling layer so the overhead views see through the arena and course lids.
    /// </summary>
    private static void AddCameras(Course course, GameObject levelManager)
    {
        int ceilingLayer = LayerMask.NameToLayer("Ceiling");
        foreach (Json entry in course.Layout["cameras"].Items)
        {
            GameObject cameraObject = MiniGrandPrixBuilder.Child(levelManager, entry["name"].AsString());
            cameraObject.transform.SetPositionAndRotation(
                course.World(course.Point(entry["at"]), entry["height_cells"].AsFloat() * course.Unit),
                Quaternion.Euler(entry["pitch_deg"].AsFloat(), entry["yaw_deg"].AsFloat(), 0));
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.fieldOfView = entry["fov_deg"].AsFloat();
            camera.nearClipPlane = 0.3f;
            camera.farClipPlane = 1000;
            if (ceilingLayer >= 0)
            {
                camera.cullingMask &= ~(1 << ceilingLayer);
            }
            camera.enabled = false;
        }
    }
    #endregion

    #region Meshes
    private static Dictionary<string, Mesh> SaveMeshes(Course course, string path)
    {
        List<Mesh> built = new List<Mesh>();
        foreach (Course.Run wall in course.Walls)
        {
            built.Add(MiniGrandPrixBuilder.Strip($"Wall {wall.Id}", wall.Points, wall.Closed, course.WallThickness, course.WallHeight));
        }

        // The main asset is an empty mesh named after the file (Unity renames the main object to it);
        // the course meshes are sub-assets, updated in place so their IDs stay stable across rebuilds
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        AssetDatabase.Refresh();
        Object main = AssetDatabase.LoadMainAssetAtPath(path);
        if (main == null)
        {
            main = new Mesh();
            AssetDatabase.CreateAsset(main, path);
        }
        ((Mesh)main).Clear();
        Dictionary<string, Mesh> existing = AssetDatabase.LoadAllAssetsAtPath(path)
            .OfType<Mesh>()
            .Where(mesh => mesh != main)
            .ToDictionary(mesh => mesh.name);
        Dictionary<string, Mesh> saved = new Dictionary<string, Mesh>();
        foreach (Mesh mesh in built)
        {
            if (existing.TryGetValue(mesh.name, out Mesh target))
            {
                target.Clear();
                target.SetVertices(mesh.vertices);
                target.SetNormals(mesh.normals);
                target.SetUVs(0, mesh.uv);
                target.SetTriangles(mesh.triangles, 0);
                target.RecalculateBounds();
                existing.Remove(mesh.name);
                saved[mesh.name] = target;
            }
            else
            {
                AssetDatabase.AddObjectToAsset(mesh, path);
                saved[mesh.name] = mesh;
            }
        }
        foreach (Mesh stale in existing.Values)
        {
            Object.DestroyImmediate(stale, true);
        }
        AssetDatabase.SaveAssets();
        return saved;
    }

    /// <summary>
    /// A flat-topped strip of a width and height along a polyline in the XZ plane, from y = 0 up:
    /// mitered at every bend, flat ends when open, no bottom face.
    /// </summary>
    private static Mesh Strip(string name, Vector2[] points, bool closed, float width, float height)
    {
        int n = points.Length;
        Vector2[] left = new Vector2[n];
        Vector2[] right = new Vector2[n];
        for (int i = 0; i < n; i++)
        {
            bool hasIn = closed || i > 0;
            bool hasOut = closed || i < n - 1;
            Vector2 normalIn = hasIn ? MiniGrandPrixBuilder.Left(points[i] - points[(i - 1 + n) % n]) : Vector2.zero;
            Vector2 normalOut = hasOut ? MiniGrandPrixBuilder.Left(points[(i + 1) % n] - points[i]) : Vector2.zero;
            Vector2 miter = (normalIn + normalOut).normalized;
            float scale = Mathf.Min(1 / Vector2.Dot(miter, hasOut ? normalOut : normalIn), MiniGrandPrixBuilder.maxMiter);
            left[i] = points[i] + miter * scale * width / 2;
            right[i] = points[i] - miter * scale * width / 2;
        }

        List<Vector3> vertices = new List<Vector3>();
        List<Vector3> normals = new List<Vector3>();
        List<int> triangles = new List<int>();
        Vector3 At(Vector2 p, float y) => new Vector3(p.x, y, p.y);
        int segments = closed ? n : n - 1;
        for (int i = 0; i < segments; i++)
        {
            int j = (i + 1) % n;
            Vector2 outward = MiniGrandPrixBuilder.Left(points[j] - points[i]);
            MiniGrandPrixBuilder.Quad(vertices, normals, triangles, At(left[i], height), At(left[j], height), At(right[j], height), At(right[i], height), Vector3.up);
            MiniGrandPrixBuilder.Quad(vertices, normals, triangles, At(left[i], 0), At(left[j], 0), At(left[j], height), At(left[i], height), At(outward, 0));
            MiniGrandPrixBuilder.Quad(vertices, normals, triangles, At(right[i], 0), At(right[j], 0), At(right[j], height), At(right[i], height), At(-outward, 0));
        }
        if (!closed)
        {
            Vector2 back = (points[0] - points[1]).normalized;
            Vector2 front = (points[n - 1] - points[n - 2]).normalized;
            MiniGrandPrixBuilder.Quad(vertices, normals, triangles, At(left[0], 0), At(right[0], 0), At(right[0], height), At(left[0], height), At(back, 0));
            MiniGrandPrixBuilder.Quad(vertices, normals, triangles, At(left[n - 1], 0), At(right[n - 1], 0), At(right[n - 1], height), At(left[n - 1], height), At(front, 0));
        }

        Mesh mesh = new Mesh { name = name };
        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, Enumerable.Repeat(new Vector2(0.5f, 0.5f), vertices.Count).ToList());
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateBounds();
        return mesh;
    }

    /// <summary>
    /// Adds a flat quad facing outward: two triangles wound so their front faces point along outward.
    /// </summary>
    private static void Quad(List<Vector3> vertices, List<Vector3> normals, List<int> triangles, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward)
    {
        int first = vertices.Count;
        vertices.AddRange(new[] { a, b, c, d });
        normals.AddRange(Enumerable.Repeat(outward.normalized, 4));
        bool forward = Vector3.Dot(Vector3.Cross(b - a, c - a), outward) > 0;
        triangles.AddRange(forward
            ? new[] { first, first + 1, first + 2, first, first + 2, first + 3 }
            : new[] { first, first + 2, first + 1, first, first + 3, first + 2 });
    }

    /// <summary>
    /// The unit normal to the left of a direction in the XZ plane (x east, y north).
    /// </summary>
    private static Vector2 Left(Vector2 direction)
    {
        Vector2 d = direction.normalized;
        return new Vector2(-d.y, d.x);
    }

    /// <summary>
    /// Unity yaw (degrees clockwise from +Z, north) of a direction in the XZ plane.
    /// </summary>
    private static float Yaw(Vector2 direction)
    {
        return Mathf.Atan2(direction.x, direction.y) * Mathf.Rad2Deg;
    }

    private static bool Overlaps(float a0, float a1, float b0, float b1)
    {
        return Mathf.Min(Mathf.Max(a0, a1), b1) - Mathf.Max(Mathf.Min(a0, a1), b0) > MiniGrandPrixBuilder.epsilon;
    }
    #endregion

    /// <summary>
    /// A parsed course layout with sizes in meters and points in world XZ, centered on the origin.
    /// </summary>
    private sealed class Course
    {
        public sealed class Run
        {
            public string Id;
            public Vector2[] Points;
            public bool Closed;
            public string Color;
            public int Layer;
        }

        public readonly Json Layout;
        public readonly Json Uav;
        /// <summary>One layout cell in meters (the uav block's cell_m, not the racecar scale).</summary>
        public readonly float Unit;
        public readonly Vector2 Size;
        public readonly float WallHeight;
        public readonly float WallThickness;
        public readonly float LineWidth;
        public readonly float LineThickness;
        public readonly float LineLayerStep;
        public readonly Run[] Walls;
        public readonly Run[] Lines;

        public Course(Json layout)
        {
            this.Layout = layout;
            this.Uav = layout["uav"];
            if (this.Uav.IsNull)
            {
                throw new ArgumentException("MiniGrandPrixBuilder: the layout has no \"uav\" block");
            }
            this.Unit = this.Uav["cell_m"].AsFloat();
            this.Size = new Vector2(layout["size_cells"][0].AsFloat(), layout["size_cells"][1].AsFloat());
            this.WallHeight = this.Meters(this.Uav["wallHeight_m"]);
            this.WallThickness = this.Meters(this.Uav["wallThickness_m"]);
            this.LineWidth = this.Meters(this.Uav["lineWidth_m"]);
            this.LineThickness = this.Meters(this.Uav["lineThickness_m"]);
            this.LineLayerStep = this.Meters(this.Uav["lineLayerStep_m"]);
            this.Walls = layout["walls"].Items.Select(this.ReadRun).ToArray();
            this.Lines = layout["lines"].Items.Select(this.ReadRun).ToArray();
        }

        /// <summary>
        /// A uav-block size in Unity units (1 unit = 1 m in UAVSim).
        /// </summary>
        public float Meters(Json value)
        {
            return value.AsFloat();
        }

        /// <summary>
        /// A layout cell point in world XZ.
        /// </summary>
        public Vector2 Point(Json cell)
        {
            return (new Vector2(cell[0].AsFloat(), cell[1].AsFloat()) - this.Size / 2) * this.Unit;
        }

        public Vector3 World(Vector2 point, float height)
        {
            return new Vector3(point.x, height, point.y);
        }

        public IEnumerable<(Vector2 A, Vector2 B)> WallSegments()
        {
            foreach (Run run in this.Walls)
            {
                int count = run.Closed ? run.Points.Length : run.Points.Length - 1;
                for (int i = 0; i < count; i++)
                {
                    yield return (run.Points[i], run.Points[(i + 1) % run.Points.Length]);
                }
            }
        }

        /// <summary>
        /// Shortens a segment by half a wall thickness at each end that meets a wall line across it.
        /// An end that continues a wall in line (a gap filler) is kept.
        /// </summary>
        public (Vector2, Vector2) TrimToWalls(Vector2 a, Vector2 b)
        {
            Vector2 direction = (b - a).normalized;
            Vector2 trimmedA = a;
            Vector2 trimmedB = b;
            foreach ((Vector2 p, Vector2 q) in this.WallSegments())
            {
                Vector2 wall = (q - p).normalized;
                if (Mathf.Abs(Vector2.Dot(wall, direction)) > 1 - MiniGrandPrixBuilder.epsilon)
                {
                    continue;
                }
                if (Course.OnSegment(a, p, q))
                {
                    trimmedA = a + direction * this.WallThickness / 2;
                }
                if (Course.OnSegment(b, p, q))
                {
                    trimmedB = b - direction * this.WallThickness / 2;
                }
            }
            return (trimmedA, trimmedB);
        }

        private static bool OnSegment(Vector2 point, Vector2 p, Vector2 q)
        {
            Vector2 closest = p + Vector2.Dot(point - p, q - p) / (q - p).sqrMagnitude * (q - p);
            float t = Vector2.Dot(closest - p, q - p) / (q - p).sqrMagnitude;
            return (closest - point).magnitude < MiniGrandPrixBuilder.epsilon && t > -MiniGrandPrixBuilder.epsilon && t < 1 + MiniGrandPrixBuilder.epsilon;
        }

        private Run ReadRun(Json value)
        {
            return new Run
            {
                Id = value["id"].AsString(),
                Points = value["points"].Items.Select(this.Point).ToArray(),
                Closed = !value["closed"].IsNull && value["closed"].AsBool(),
                Color = value["color"].IsNull ? null : value["color"].AsString(),
                Layer = value["layer"].IsNull ? 0 : value["layer"].AsInt(),
            };
        }
    }

    /// <summary>
    /// A minimal read-only JSON value (UAVSim has no JSON library, and JsonUtility cannot read the
    /// layout's nested arrays). A missing key or index reads as null rather than throwing.
    /// </summary>
    private sealed class Json
    {
        private static readonly Json nullValue = new Json(null);
        private readonly object value;

        private Json(object value)
        {
            this.value = value;
        }

        public bool IsNull { get { return this.value == null; } }

        public Json this[string key]
        {
            get
            {
                return this.value is Dictionary<string, Json> map && map.TryGetValue(key, out Json item) ? item : Json.nullValue;
            }
        }

        public Json this[int index]
        {
            get
            {
                return this.value is List<Json> list && index >= 0 && index < list.Count ? list[index] : Json.nullValue;
            }
        }

        public int Count { get { return this.value is List<Json> list ? list.Count : 0; } }

        public IEnumerable<Json> Items { get { return this.value is List<Json> list ? list : Enumerable.Empty<Json>(); } }

        public string AsString() { return (string)this.value; }

        public float AsFloat() { return (float)(double)this.value; }

        public int AsInt() { return (int)Math.Round((double)this.value); }

        public bool AsBool() { return (bool)this.value; }

        public static Json Parse(string text)
        {
            int position = 0;
            Json result = Json.ParseValue(text, ref position);
            Json.SkipWhitespace(text, ref position);
            if (position != text.Length)
            {
                throw new FormatException($"JSON: unexpected text at {position}");
            }
            return result;
        }

        private static Json ParseValue(string text, ref int position)
        {
            Json.SkipWhitespace(text, ref position);
            if (position >= text.Length)
            {
                throw new FormatException("JSON: unexpected end of text");
            }
            char c = text[position];
            if (c == '{')
            {
                position++;
                Dictionary<string, Json> map = new Dictionary<string, Json>();
                Json.SkipWhitespace(text, ref position);
                if (text[position] == '}')
                {
                    position++;
                    return new Json(map);
                }
                while (true)
                {
                    Json.SkipWhitespace(text, ref position);
                    string key = Json.ParseString(text, ref position);
                    Json.SkipWhitespace(text, ref position);
                    Json.Expect(text, ref position, ':');
                    map[key] = Json.ParseValue(text, ref position);
                    Json.SkipWhitespace(text, ref position);
                    if (text[position] == ',')
                    {
                        position++;
                        continue;
                    }
                    Json.Expect(text, ref position, '}');
                    return new Json(map);
                }
            }
            if (c == '[')
            {
                position++;
                List<Json> list = new List<Json>();
                Json.SkipWhitespace(text, ref position);
                if (text[position] == ']')
                {
                    position++;
                    return new Json(list);
                }
                while (true)
                {
                    list.Add(Json.ParseValue(text, ref position));
                    Json.SkipWhitespace(text, ref position);
                    if (text[position] == ',')
                    {
                        position++;
                        continue;
                    }
                    Json.Expect(text, ref position, ']');
                    return new Json(list);
                }
            }
            if (c == '"')
            {
                return new Json(Json.ParseString(text, ref position));
            }
            if (text.Length - position >= 4 && string.CompareOrdinal(text, position, "true", 0, 4) == 0)
            {
                position += 4;
                return new Json(true);
            }
            if (text.Length - position >= 5 && string.CompareOrdinal(text, position, "false", 0, 5) == 0)
            {
                position += 5;
                return new Json(false);
            }
            if (text.Length - position >= 4 && string.CompareOrdinal(text, position, "null", 0, 4) == 0)
            {
                position += 4;
                return Json.nullValue;
            }

            int start = position;
            while (position < text.Length && "+-0123456789.eE".IndexOf(text[position]) >= 0)
            {
                position++;
            }
            if (position == start)
            {
                throw new FormatException($"JSON: unexpected '{c}' at {position}");
            }
            return new Json(double.Parse(text.Substring(start, position - start), NumberStyles.Float, CultureInfo.InvariantCulture));
        }

        private static string ParseString(string text, ref int position)
        {
            Json.Expect(text, ref position, '"');
            StringBuilder builder = new StringBuilder();
            while (text[position] != '"')
            {
                char c = text[position++];
                if (c != '\\')
                {
                    builder.Append(c);
                    continue;
                }
                char escape = text[position++];
                switch (escape)
                {
                    case 'n': builder.Append('\n'); break;
                    case 't': builder.Append('\t'); break;
                    case 'r': builder.Append('\r'); break;
                    case 'b': builder.Append('\b'); break;
                    case 'f': builder.Append('\f'); break;
                    case 'u':
                        builder.Append((char)int.Parse(text.Substring(position, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                        position += 4;
                        break;
                    default: builder.Append(escape); break;
                }
            }
            position++;
            return builder.ToString();
        }

        private static void SkipWhitespace(string text, ref int position)
        {
            while (position < text.Length && char.IsWhiteSpace(text[position]))
            {
                position++;
            }
        }

        private static void Expect(string text, ref int position, char expected)
        {
            if (position >= text.Length || text[position] != expected)
            {
                throw new FormatException($"JSON: expected '{expected}' at {position}");
            }
            position++;
        }
    }
}
