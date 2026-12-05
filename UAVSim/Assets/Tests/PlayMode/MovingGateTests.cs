using System.Collections;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>
/// MovingGate cycle: start delay (hold in place), move out, hold, move back, hold, repeat.
/// </summary>
public class MovingGateTests
{
    private static void Set(MovingGate gate, string field, object value)
    {
        typeof(MovingGate).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(gate, value);
    }

    [UnityTest]
    public IEnumerator HoldsThenSinksThenHoldsThenRises()
    {
        GameObject wall = new GameObject("TestGate");
        wall.transform.position = new Vector3(0, 7, 0);
        MovingGate gate = wall.AddComponent<MovingGate>();
        // A scaled-down copy of the Mini Grand Prix cycle: delay 0.6 s, move 0.4 s, hold 0.6 s
        MovingGateTests.Set(gate, "direction", Vector3.down);
        MovingGateTests.Set(gate, "moveDistance", 4f);
        MovingGateTests.Set(gate, "moveSpeed", 10f);
        MovingGateTests.Set(gate, "holdTime", 0.6f);
        MovingGateTests.Set(gate, "startDelay", 0.6f);

        yield return new WaitForSeconds(0.3f);
        Assert.That(wall.transform.position.y, Is.EqualTo(7).Within(0.01f), "holds in place during the start delay");

        yield return new WaitForSeconds(0.9f);   // t = 1.2: done sinking (0.6 + 0.4), holding down
        Assert.That(wall.transform.position.y, Is.EqualTo(3).Within(0.01f), "sunk by moveDistance");

        yield return new WaitForSeconds(0.9f);   // t = 2.1: hold ends at 1.6, rise ends at 2.0
        Assert.That(wall.transform.position.y, Is.EqualTo(7).Within(0.01f), "back up after the hold");

        Object.Destroy(wall);
    }
}
