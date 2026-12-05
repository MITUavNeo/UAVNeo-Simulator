using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Checks the level list (LevelCollection) against the build settings and the scenes themselves, so
/// a new or moved level cannot point at the wrong scene.
/// </summary>
public class LevelCollectionTests
{
    private static IEnumerable<LevelInfo> Levels()
    {
        return LevelCollection.LevelCollections.SelectMany(collection => collection.Levels);
    }

    private static string ScenePath(int buildIndex)
    {
        EditorBuildSettingsScene[] scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).ToArray();
        return buildIndex >= 0 && buildIndex < scenes.Length ? scenes[buildIndex].path : null;
    }

    [Test]
    public void EveryBuildScenePathExists()
    {
        string[] missing = EditorBuildSettings.scenes.Where(scene => !File.Exists(scene.path)).Select(scene => scene.path).ToArray();
        Assert.That(missing, Is.Empty, "Build settings list scenes that do not exist");
    }

    [Test]
    public void EveryLevelBuildIndexHasAScene()
    {
        foreach (LevelInfo level in LevelCollectionTests.Levels())
        {
            Assert.That(LevelCollectionTests.ScenePath(level.BuildIndex), Is.Not.Null, $"[{level.DisplayName}] BuildIndex {level.BuildIndex} is not in the build settings");
            if (level.AutograderLevels == null)
            {
                continue;
            }
            for (int i = 0; i < level.AutograderLevels.Length; i++)
            {
                Assert.That(LevelCollectionTests.ScenePath(level.AutograderBuildIndex + i), Is.Not.Null,
                    $"[{level.DisplayName}] autograder tier {i} (build index {level.AutograderBuildIndex + i}) is not in the build settings");
            }
        }
    }

    [Test]
    public void AutograderLevelCodesAreUnique()
    {
        string[] codes = LevelCollectionTests.Levels().Where(level => level.AutograderLevels != null).Select(level => level.AutograderLevelCode).ToArray();
        Assert.That(codes, Is.Unique);
        Assert.That(codes, Has.None.Null.And.None.Empty);
    }

    [Test]
    public void LevelNamesGiveUniqueLaunchIds()
    {
        string[] ids = LevelCollectionTests.Levels().Select(level => LaunchOptions.Slug(level.DisplayName)).ToArray();
        Assert.That(ids, Is.Unique, "-uavsim-level ids (display-name slugs) collide");
    }

    [Test]
    public void CheckpointCountsMatchScenes()
    {
        foreach (LevelInfo level in LevelCollectionTests.Levels())
        {
            EditorSceneManager.OpenScene(LevelCollectionTests.ScenePath(level.BuildIndex), OpenSceneMode.Single);
            int checkpoints = Object.FindObjectsByType<KeyPoint>().Count(point => point.Type == KeyPoint.KeyPointType.Checkpoint);
            Assert.That(checkpoints, Is.EqualTo(level.NumCheckpoints), $"[{level.DisplayName}] NumCheckpoints");
        }
    }

    [Test]
    public void AutograderScenesHaveAManager()
    {
        foreach (LevelInfo level in LevelCollectionTests.Levels().Where(level => level.AutograderLevels != null))
        {
            for (int i = 0; i < level.AutograderLevels.Length; i++)
            {
                string path = LevelCollectionTests.ScenePath(level.AutograderBuildIndex + i);
                EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                Assert.That(Object.FindAnyObjectByType<AutograderManager>(), Is.Not.Null, $"[{level.DisplayName}] {path} has no AutograderManager");
            }
        }
    }
}
