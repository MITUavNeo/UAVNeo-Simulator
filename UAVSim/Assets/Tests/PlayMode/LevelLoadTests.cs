using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>
/// Every level in the level list loads in Exploration, runs 30 frames without a logged error (the
/// test framework fails on any unexpected error log), and spawns a drone. Catches missing scripts,
/// broken references and bad build indices.
/// </summary>
public class LevelLoadTests
{
    private static IEnumerable Ids()
    {
        return PlayModeLevels.Ids();
    }

    [UnityTest]
    public IEnumerator LoadsInExploration([ValueSource(nameof(Ids))] string id)
    {
        yield return PlayModeLevels.Load(id, LevelManagerMode.Exploration, 30);
        Assert.That(LevelManager.GetDrone(0), Is.Not.Null, $"[{id}] spawned no drone");
        yield return PlayModeLevels.Unload();
    }
}
