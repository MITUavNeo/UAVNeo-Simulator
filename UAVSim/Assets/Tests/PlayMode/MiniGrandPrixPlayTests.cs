using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>
/// Course rules in the Mini Grand Prix (Fall 2026) exploration scene, with the drone pushed through
/// the triggers at 7 m: the finish counts only after the gate, both lines are one-way, and touching a
/// pillar resets the drone to its last checkpoint.
/// </summary>
public class MiniGrandPrixPlayTests
{
    private const string id = "mini-grand-prix-fall-2026";
    private const float speed = 8;
    private const float altitude = 7;

    /// <summary>
    /// Layout cell (x, z) to world at flight altitude: 4 m cells, course centered on the origin.
    /// </summary>
    private static Vector3 Cell(float x, float z)
    {
        return new Vector3((x - 10) * 4, MiniGrandPrixPlayTests.altitude, (z - 10) * 4);
    }

    /// <summary>
    /// Places the drone at a point and drives it along a direction for a time, re-applying the velocity
    /// every physics step (the unarmed drone would otherwise fall). Stops early if the drone is reset
    /// (jumps more than a step's travel).
    /// </summary>
    private static IEnumerator Push(Rigidbody body, Vector3 from, Vector3 direction, float seconds)
    {
        body.position = from;
        body.transform.position = from;
        body.rotation = Quaternion.LookRotation(direction);
        Vector3 previous = from;
        for (float t = 0; t < seconds; t += Time.fixedDeltaTime)
        {
            body.linearVelocity = direction.normalized * MiniGrandPrixPlayTests.speed;
            body.angularVelocity = Vector3.zero;
            yield return new WaitForFixedUpdate();
            if ((body.position - previous).magnitude > MiniGrandPrixPlayTests.speed * Time.fixedDeltaTime * 3)
            {
                yield break;
            }
            previous = body.position;
        }
    }

    [UnityTest]
    public IEnumerator FinishCountsOnlyAfterTheGateAndBothAreOneWay()
    {
        yield return PlayModeLevels.Load(MiniGrandPrixPlayTests.id, LevelManagerMode.Exploration, 10);
        Rigidbody body = LevelManager.GetDrone(0).GetComponent<Rigidbody>();
        Assert.That(body, Is.Not.Null);

        // The finish line (x = 4) right after the start, before the gate: ignored
        yield return MiniGrandPrixPlayTests.Push(body, MiniGrandPrixPlayTests.Cell(2.5f, 18.5f), Vector3.right, 1.0f);
        Assert.That(LevelManager.CurrentKeyPoint(0), Is.EqualTo(0), "finish before the gate must not count");

        // The gate (x = 17) the wrong way (east): ignored
        yield return MiniGrandPrixPlayTests.Push(body, MiniGrandPrixPlayTests.Cell(16, 13), Vector3.right, 0.75f);
        Assert.That(LevelManager.CurrentKeyPoint(0), Is.EqualTo(0), "gate crossed eastward must not count");

        // The gate the right way (west): checkpoint 0
        yield return MiniGrandPrixPlayTests.Push(body, MiniGrandPrixPlayTests.Cell(18, 13), Vector3.left, 0.75f);
        Assert.That(LevelManager.CurrentKeyPoint(0), Is.EqualTo(1), "gate crossed westward counts");

        // The finish the wrong way (west): ignored
        yield return MiniGrandPrixPlayTests.Push(body, MiniGrandPrixPlayTests.Cell(5, 18.5f), Vector3.left, 0.75f);
        Assert.That(LevelManager.CurrentKeyPoint(0), Is.EqualTo(1), "finish crossed westward must not count");

        // The finish the right way (east), after the gate: finished
        yield return MiniGrandPrixPlayTests.Push(body, MiniGrandPrixPlayTests.Cell(2.5f, 18.5f), Vector3.right, 1.0f);
        Assert.That(LevelManager.CurrentKeyPoint(0), Is.EqualTo(2), "finish after the gate counts");

        yield return PlayModeLevels.Unload();
    }

    [UnityTest]
    public IEnumerator TouchingAPillarResetsToTheLastCheckpoint()
    {
        yield return PlayModeLevels.Load(MiniGrandPrixPlayTests.id, LevelManagerMode.Exploration, 10);
        Rigidbody body = LevelManager.GetDrone(0).GetComponent<Rigidbody>();

        // Before the gate: back to the start
        yield return MiniGrandPrixPlayTests.Push(body, MiniGrandPrixPlayTests.Cell(14.5f, 13), Vector3.forward, 1);
        Vector3 start = MiniGrandPrixPlayTests.Cell(3.5f, 19);
        Assert.That(Vector2.Distance(new Vector2(body.position.x, body.position.z), new Vector2(start.x, start.z)), Is.LessThan(1), "reset to the start");

        // Through the gate, then into the same pillar: back to the gate
        yield return MiniGrandPrixPlayTests.Push(body, MiniGrandPrixPlayTests.Cell(18, 13), Vector3.left, 0.75f);
        Assert.That(LevelManager.CurrentKeyPoint(0), Is.EqualTo(1));
        yield return MiniGrandPrixPlayTests.Push(body, MiniGrandPrixPlayTests.Cell(14.5f, 13), Vector3.forward, 1);
        Vector3 gate = MiniGrandPrixPlayTests.Cell(17, 13);
        Assert.That(Vector2.Distance(new Vector2(body.position.x, body.position.z), new Vector2(gate.x, gate.z)), Is.LessThan(1), "reset to the gate");

        yield return PlayModeLevels.Unload();
    }
}
