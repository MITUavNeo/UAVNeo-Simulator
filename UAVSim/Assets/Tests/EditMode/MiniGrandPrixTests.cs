using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Checks the built Mini Grand Prix (Fall 2026) scenes against the shared layout and the owner's UAV
/// decisions. Rebuild with the MiniGrandPrixBuilder (MiniGrandPrixBuilder.BuildFromCommandLine) if
/// these fail after a layout change.
/// </summary>
public class MiniGrandPrixTests
{
    private const string scenePath = "Assets/Scenes/Final_Challenge/MiniGrandPrix_Fall2026/MiniGrandPrix_Fall2026.unity";
    private const string autograderScenePath = "Assets/Scenes/Final_Challenge/MiniGrandPrix_Fall2026/Autograder/MiniGrandPrix_Fall2026_Autograder.unity";
    private const float tolerance = 1e-3f;

    /// <summary>
    /// Layout cell (x, z) to world XZ: 4 m cells, course centered on the origin.
    /// </summary>
    private static Vector3 World(float x, float z, float y = 0)
    {
        return new Vector3((x - 10) * 4, y, (z - 10) * 4);
    }

    private static void Open(string path)
    {
        EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
    }

    private static Transform Group(string name)
    {
        GameObject course = GameObject.Find("Course");
        Assert.That(course, Is.Not.Null, "No Course root; run MiniGrandPrixBuilder");
        Transform group = course.transform.Find(name);
        Assert.That(group, Is.Not.Null, $"No Course/{name}");
        return group;
    }

    private static T Field<T>(Object target, string name, System.Func<SerializedProperty, T> read)
    {
        SerializedProperty property = new SerializedObject(target).FindProperty(name);
        Assert.That(property, Is.Not.Null, $"{target.GetType().Name}.{name}");
        return read(property);
    }

    [TestCase(scenePath)]
    [TestCase(autograderScenePath)]
    public void CourseHasEveryPiece(string path)
    {
        MiniGrandPrixTests.Open(path);
        Assert.That(MiniGrandPrixTests.Group("Walls").childCount, Is.EqualTo(3), "wall runs");
        Assert.That(MiniGrandPrixTests.Group("Blocks").childCount, Is.EqualTo(16), "15 pillars + the east divider");
        Assert.That(MiniGrandPrixTests.Group("Moving Walls").childCount, Is.EqualTo(12), "moving walls");
        Assert.That(MiniGrandPrixTests.Group("Stoplights").childCount, Is.EqualTo(25), "stoplights");
        Assert.That(MiniGrandPrixTests.Group("Lines").childCount, Is.EqualTo(21), "line runs");
        Assert.That(Object.FindAnyObjectByType<MapLineCourse>(), Is.Not.Null, "overhead-map line feed");
    }

    [Test]
    public void WallsBlocksAndMovingWallsResetTheDrone()
    {
        MiniGrandPrixTests.Open(scenePath);
        foreach (string group in new[] { "Walls", "Blocks", "Moving Walls" })
        {
            Collider[] colliders = MiniGrandPrixTests.Group(group).GetComponentsInChildren<Collider>();
            Assert.That(colliders, Is.Not.Empty, group);
            foreach (Collider collider in colliders)
            {
                Assert.That(collider.isTrigger, Is.True, $"{group}/{collider.name} is a trigger");
                Assert.That(collider.GetComponent<ResetOnCollide>(), Is.Not.Null, $"{group}/{collider.name} resets the drone");
            }
        }
    }

    [Test]
    public void MovingWallsSinkInStep()
    {
        MiniGrandPrixTests.Open(scenePath);
        MovingGate[] gates = MiniGrandPrixTests.Group("Moving Walls").GetComponentsInChildren<MovingGate>();
        Assert.That(gates.Length, Is.EqualTo(12));
        foreach (MovingGate gate in gates)
        {
            Assert.That(MiniGrandPrixTests.Field(gate, "direction", p => p.vector3Value), Is.EqualTo(Vector3.down), gate.name);
            Assert.That(MiniGrandPrixTests.Field(gate, "moveDistance", p => p.floatValue), Is.EqualTo(14.05f).Within(tolerance), gate.name);
            Assert.That(MiniGrandPrixTests.Field(gate, "moveSpeed", p => p.floatValue), Is.EqualTo(14.05f / 2).Within(tolerance), $"{gate.name}: 2 s per move");
            Assert.That(MiniGrandPrixTests.Field(gate, "holdTime", p => p.floatValue), Is.EqualTo(3).Within(tolerance), gate.name);
            Assert.That(MiniGrandPrixTests.Field(gate, "startDelay", p => p.floatValue), Is.EqualTo(3).Within(tolerance), $"{gate.name}: opens with a 3 s hold");
            Assert.That(gate.GetComponent<Renderer>().sharedMaterial.name, Is.EqualTo("YellowFlat"), gate.name);
            Assert.That(gate.transform.position.y, Is.EqualTo(7).Within(tolerance), $"{gate.name} starts up (blocking)");
        }
    }

    [Test]
    public void StoplightsShowTheLayoutSignalsInLabBColors()
    {
        MiniGrandPrixTests.Open(scenePath);
        Stoplight[] lights = MiniGrandPrixTests.Group("Stoplights").GetComponentsInChildren<Stoplight>();
        Assert.That(lights.Length, Is.EqualTo(25));

        // A sample from the layout: (4,16) stop, (7,16) left, (7,13) straight, (10,16) right
        (int x, int z, Stoplight.Signal signal)[] expected =
        {
            (4, 16, Stoplight.Signal.Stop), (7, 16, Stoplight.Signal.Left), (7, 13, Stoplight.Signal.Straight), (10, 16, Stoplight.Signal.Right),
            (16, 4, Stoplight.Signal.Straight), (13, 7, Stoplight.Signal.Stop),
        };
        foreach ((int x, int z, Stoplight.Signal signal) in expected)
        {
            Stoplight light = lights.FirstOrDefault(l => (l.transform.position - MiniGrandPrixTests.World(x, z, 7)).magnitude < 0.01f);
            Assert.That(light, Is.Not.Null, $"stoplight at cell ({x}, {z})");
            Assert.That((Stoplight.Signal)MiniGrandPrixTests.Field(light, "signalIndex", p => p.intValue), Is.EqualTo(signal), $"cell ({x}, {z})");
        }
        Assert.That(lights.All(l => Mathf.Abs(l.transform.position.y - 7) < tolerance), "stoplights centered at 7 m");
    }

    [Test]
    public void GlassCeilingSitsJustAboveTheWalls()
    {
        MiniGrandPrixTests.Open(scenePath);
        Transform ceiling = GameObject.Find("Course").transform.Find("Ceiling");
        Assert.That(ceiling, Is.Not.Null);
        Bounds bounds = ceiling.GetComponent<Renderer>().bounds;
        Assert.That(bounds.min.y, Is.EqualTo(14.02f).Within(tolerance), "ceiling bottom (walls end at 14.00)");
        Assert.That(ceiling.gameObject.layer, Is.EqualTo(LayerMask.NameToLayer("Ceiling")));
        Assert.That(ceiling.GetComponent<Collider>().isTrigger, Is.False, "solid lid");
        Assert.That(ceiling.GetComponent<Renderer>().sharedMaterial.name, Is.EqualTo("VentGlass"));
    }

    [Test]
    public void LineTopsAreNeverCoplanar()
    {
        MiniGrandPrixTests.Open(scenePath);
        float[] tops = MiniGrandPrixTests.Group("Lines").GetComponentsInChildren<Renderer>()
            .Select(renderer => Mathf.Round(renderer.bounds.max.y * 1000) / 1000).Distinct().OrderByDescending(y => y).ToArray();
        Assert.That(tops, Is.EqualTo(new[] { 0.06f, 0.055f, 0.04f, 0.035f }).Within(tolerance),
            "main strip > main disc > branch strip > branch disc");
    }

    [Test]
    public void KeyPointsMatchTheLayout()
    {
        MiniGrandPrixTests.Open(scenePath);
        KeyPoint[] points = Object.FindObjectsByType<KeyPoint>().OrderBy(point => point).ToArray();
        Assert.That(points.Select(point => point.Type), Is.EqualTo(new[] { KeyPoint.KeyPointType.Start, KeyPoint.KeyPointType.Checkpoint, KeyPoint.KeyPointType.Finish }));

        Vector3 lift = Vector3.up * LevelManager.defaultSpawnHeight;
        Assert.That(points.All(point => Mathf.Abs(point.transform.position.y - LevelManager.defaultSpawnHeight) < 0.01f),
            "spawn and reset poses at spawn height (at floor level the drone flips on entry)");
        Assert.That((points[0].transform.position - MiniGrandPrixTests.World(3.5f, 19) - lift).magnitude, Is.LessThan(0.01f), "start");
        Assert.That(points[0].transform.eulerAngles.y, Is.EqualTo(90).Within(0.01f), "start heads east");

        Assert.That((points[1].transform.position - MiniGrandPrixTests.World(17, 13) - lift).magnitude, Is.LessThan(0.01f), "gate checkpoint");
        foreach (KeyPoint point in points.Skip(1))
        {
            Bounds trigger = point.GetComponent<BoxCollider>().bounds;
            Assert.That(trigger.min.y, Is.EqualTo(0).Within(0.01f), $"{point.name} trigger reaches the floor");
            Assert.That(trigger.max.y, Is.EqualTo(14).Within(0.01f), $"{point.name} trigger reaches the wall tops");
        }
        Transform pad = Object.FindObjectsByType<Transform>(FindObjectsInactive.Include).FirstOrDefault(t => t.name == "LandingPad");
        Assert.That(pad == null || !pad.gameObject.activeInHierarchy, "arena landing pad is off");
        Assert.That(points[1].transform.eulerAngles.y, Is.EqualTo(270).Within(0.01f), "gate heads west");
        Assert.That(points[2].transform.position.x, Is.EqualTo(MiniGrandPrixTests.World(4, 0).x).Within(0.01f), "finish line x");
        Assert.That(points[2].transform.eulerAngles.y, Is.EqualTo(90).Within(0.01f), "finish heads east");

        foreach (KeyPoint point in points.Skip(1))
        {
            Assert.That(MiniGrandPrixTests.Field(point, "oneWay", p => p.boolValue), Is.True, $"{point.name} is one-way");
            Assert.That(point.gameObject.layer, Is.EqualTo(LayerMask.NameToLayer("UI")), $"{point.name} on the UI layer");
        }
    }

    [Test]
    public void AutograderGradesTheGateThenTheFinish()
    {
        MiniGrandPrixTests.Open(autograderScenePath);
        AutograderManager manager = Object.FindAnyObjectByType<AutograderManager>();
        Assert.That(manager, Is.Not.Null);
        DestinationPoint[] tasks = manager.GetComponentsInChildren<DestinationPoint>();
        Assert.That(tasks.Length, Is.EqualTo(2));
        Assert.That(tasks.Select(task => MiniGrandPrixTests.Field(task, "points", p => p.floatValue)), Is.EqualTo(new[] { 10f, 15f }));
        Assert.That(tasks.All(task => MiniGrandPrixTests.Field(task, "oneWay", p => p.boolValue)), "one-way tasks");
        Assert.That(tasks.All(task => task.gameObject.layer == LayerMask.NameToLayer("UI")), "tasks on the UI layer");
        Assert.That(tasks[0].transform.eulerAngles.y, Is.EqualTo(270).Within(0.01f), "gate first");
    }

    [Test]
    public void LevelIsRegistered()
    {
        LevelInfo level = LevelCollection.LevelCollections.SelectMany(c => c.Levels).Single(l => LaunchOptions.Slug(l.DisplayName) == "mini-grand-prix-fall-2026");
        EditorBuildSettingsScene[] scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).ToArray();
        Assert.That(scenes[level.BuildIndex].path, Is.EqualTo(scenePath));
        Assert.That(scenes[level.AutograderBuildIndex].path, Is.EqualTo(autograderScenePath));
        Assert.That(level.AutograderLevelCode, Is.EqualTo("mgp2026_fall"));
        Assert.That(level.AutograderLevels.Single().MaxPoints, Is.EqualTo(25));
        Assert.That(level.AutograderLevels.Single().TimeLimit, Is.EqualTo(120));
    }
}
