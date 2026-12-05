using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Shared helpers for PlayMode tests: load levels the way the main menu does, with saved data kept in
/// a scratch folder so tests never touch the user's saves.
/// </summary>
public static class PlayModeLevels
{
    /// <summary>
    /// Every level in the level list, by launch id (slug of its display name).
    /// </summary>
    public static IEnumerable<string> Ids()
    {
        return LevelCollection.LevelCollections.SelectMany(collection => collection.Levels).Select(level => LaunchOptions.Slug(level.DisplayName));
    }

    public static LevelInfo Find(string id)
    {
        return LevelCollection.LevelCollections.SelectMany(collection => collection.Levels).Single(level => LaunchOptions.Slug(level.DisplayName) == id);
    }

    public static void UseScratchData()
    {
        SavedDataManager.DataDirectoryOverride = Path.Combine(Path.GetTempPath(), "uavsim-playmode-data");
    }

    /// <summary>
    /// Loads a level in a mode and waits a few frames for it to spawn the drone.
    /// </summary>
    public static IEnumerator Load(string id, LevelManagerMode mode, int frames = 5)
    {
        PlayModeLevels.UseScratchData();
        LevelInfo level = PlayModeLevels.Find(id);
        LevelManager.NumPlayers = 1;
        LevelManager.LevelManagerMode = mode;
        LevelManager.LevelInfo = level;
        SceneManager.LoadScene(mode == LevelManagerMode.Autograder ? level.AutograderBuildIndex : level.BuildIndex, LoadSceneMode.Single);
        for (int i = 0; i < frames; i++)
        {
            yield return null;
        }
    }

    /// <summary>
    /// Leaves the level for the main menu (releasing the Python ports) and waits a frame.
    /// </summary>
    public static IEnumerator Unload()
    {
        SceneManager.LoadScene(LevelCollection.MainMenuBuildIndex, LoadSceneMode.Single);
        yield return null;
        yield return null;
    }
}
