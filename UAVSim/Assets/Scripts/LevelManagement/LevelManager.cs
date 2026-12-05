using System;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// The possible modes of the simulation.
/// </summary>
public enum SimulationMode
{
    DefaultFlight,
    UserProgram,
    Wait,
    Finished
}

/// <summary>
/// The possible modes in which a level can be run.
/// </summary>
public enum LevelManagerMode
{
    Exploration,
    Autograder,
    Race
}

/// <summary>
/// The top level controller managing a simulation level.
/// </summary>
public class LevelManager : MonoBehaviour
{
    #region Set in Unity Editor
    /// <summary>
    /// The prefab which is copied to spawn players.
    /// </summary>
    [SerializeField]
    private GameObject playerPrefab;

    /// <summary>
    /// The prefab which is copied to create the Heads Up Display (HUD).
    /// </summary>
    [SerializeField]
    private GameObject hudPrefab;

    /// <summary>
    /// The prefab which is copied to create the screen manager for a race with multiple drones.
    /// </summary>
    [SerializeField]
    private GameObject raceScreenPrefab;

    /// <summary>
    /// The default start key point, with a position and rotation of zero.
    /// </summary>
    [SerializeField]
    private GameObject defaultStart;

    // The Unity Editor does not support jagged arrays,
    // so we resort to hard coding settable positions for up to four drones.

    /// <summary>
    /// The offsets from which two drones will be spawned from the start point.
    /// </summary>
    [SerializeField]
    private Vector3[] twoDroneSpawnOffsets = { new Vector3(-4, 0, 0), new Vector3(4, 0, 0) };

    /// <summary>
    /// The offsets from which three drones will be spawned from the start point.
    /// </summary>
    [SerializeField]
    private Vector3[] threeDroneSpawnOffsets = { new Vector3(-5, 0, 0), new Vector3(0, 0, 0), new Vector3(5, 0, 0) };

    /// <summary>
    /// The offsets from which four drones will be spawned from the start point.
    /// </summary>
    [SerializeField]
    private Vector3[] fourDroneSpawnOffsets = { new Vector3(-4, 0, 0), new Vector3(4, 0, 0), new Vector3(-4, 0, -8), new Vector3(4, 0, -8) };
    #endregion

    #region Constants
    /// <summary>
    /// The width and height of a race camera view texture.
    /// </summary>
    private static readonly int[] raceScreenTextureDimensions = { 960, 600 };

    /// <summary>
    /// The minimum time scale at which the simulation can run.
    /// </summary>
    private const float minTimeScale = 1.0f / 64.0f;

    /// <summary>
    /// The height in meters above the ground at which a default start point is
    /// created when a scene does not author its own KeyPoint. The drone's body
    /// collider sits flush with the floor at its origin, so spawning exactly at
    /// y = 0 makes it interpenetrate the floor and settle tilted (skewing the
    /// camera sensors). A small positive clearance lets it drop and rest level.
    /// </summary>
    public const float defaultSpawnHeight = 0.5f;

    /// <summary>
    /// Extra vertical clearance (meters) added to every authored spawn point. The
    /// uav-neo-2 airframe's body extends a few cm below the prefab origin, so
    /// spawning exactly at a scene's KeyPoint height let the bottom clip into and
    /// shove the floor. This lifts the drone just enough to drop and rest on the
    /// spawn pad instead of interpenetrating it.
    /// </summary>
    private const float spawnClearance = 0.06f;
    #endregion

    #region Public Interface
    /// <summary>
    /// The number of players (drones) in the level.
    /// </summary>
    public static int NumPlayers = 1;

    /// <summary>
    /// True if the current simulation is an evaluation run.
    /// </summary>
    public static LevelManagerMode LevelManagerMode;

    /// <summary>
    /// The info of the current level.
    /// </summary>
    public static LevelInfo LevelInfo = LevelInfo.DefaultLevel;

    /// <summary>
    /// The total time penalty in seconds added to the level.
    /// </summary>
    public static float TimePenalty { get { return LevelManager.instance.timePenalty; } }

    /// <summary>
    /// The index of the most recent key point a drone passed (0 = start, then checkpoints, then finish).
    /// Read by RunDiagnostics and tests.
    /// </summary>
    public static int CurrentKeyPoint(int droneIndex = 0)
    {
        return LevelManager.instance != null && LevelManager.instance.curKeyPoints != null ? LevelManager.instance.curKeyPoints[droneIndex] : 0;
    }

    /// <summary>
    /// Displays a simulation error to the screen manager and logs it to standard error.
    /// </summary>
    /// <param name="errorText">A message describing the error.</param>
    public static void HandleError(string errorText)
    {
        if (LevelManager.LevelManagerMode == LevelManagerMode.Autograder)
        {
            LevelManager.instance.autograderManager.HandleError();
            LevelManager.FinishAutograder();
        }
        else
        {
            LevelManager.instance.simulationMode = LevelManager.LevelManagerMode == LevelManagerMode.Exploration ? SimulationMode.DefaultFlight : SimulationMode.Wait;
            LevelManager.instance.screenManager.UpdateMode(LevelManager.instance.simulationMode);

            errorText = $">> Error: {errorText} Returning to {LevelManager.instance.simulationMode} mode.";
            LevelManager.instance.screenManager.ShowError(errorText);
        }

        Debug.LogError(errorText);
    }

    /// <summary>
    /// Show a text message to the user on the screen.
    /// </summary>
    /// <param name="message">The text to show.</param>
    /// <param name="color">The color of the text.</param>
    /// <param name="persistTime">The time in seconds the text is shown.</param>
    public static void ShowMessage(string text, Color color, float persistTime)
    {
        LevelManager.instance.screenManager.ShowMessage(text, color, persistTime);
    }

    /// <summary>
    /// Handles when a drone passes a checkpoint.
    /// </summary>
    /// <param name="droneIndex">The index of the drone which passed the checkpoint.</param>
    /// <param name="checkpointIndex">The index of the checkpoint which was passed.</param>
    public static void HandleCheckpoint(int droneIndex, int checkpointIndex)
    {
        // Only count the checkpoint if the drone has not passed this checkpoint (or a later one) yet
        if (!LevelManager.instance.failed && LevelManager.instance.curKeyPoints[droneIndex] <= checkpointIndex)
        {
            // Add 1 to account for the start, making this a key point index
            checkpointIndex++;
            LevelManager.instance.curKeyPoints[droneIndex] = checkpointIndex;

            if (LevelManager.LevelManagerMode == LevelManagerMode.Race && droneIndex == 0)
            {
                LevelManager.instance.keyPointDurations[checkpointIndex] = LevelManager.instance.CurTime - LevelManager.instance.prevKeyPointTime;
                LevelManager.instance.prevKeyPointTime = LevelManager.instance.CurTime;
            }
        }
    }

    /// <summary>
    /// Handles when a drone passes the finish line.
    /// </summary>
    /// <param name="droneIndex">The index of the drone which passed the finish line.</param>
    public static void HandleFinish(int droneIndex)
    {
        int finishIndex = LevelManager.instance.keyPoints.Length - 1;

        // Only count if the drone passed every checkpoint and has not finished yet
        if (!LevelManager.instance.failed && LevelManager.instance.curKeyPoints[droneIndex] == finishIndex - 1)
        {
            LevelManager.instance.curKeyPoints[droneIndex] = finishIndex;

            if (LevelManager.LevelManagerMode == LevelManagerMode.Race)
            {
                if (droneIndex == 0)
                {
                    LevelManager.instance.keyPointDurations[finishIndex] = LevelManager.instance.CurTime - LevelManager.instance.prevKeyPointTime;
                    LevelManager.instance.totalDuration = LevelManager.instance.CurTime;
                }

                // Trigger a win when all drones have finished
                if (LevelManager.instance.curKeyPoints.All(x => x == finishIndex))
                {
                    bool isNewBestTime =
                        LevelManager.NumPlayers == 1 &&
                        SavedDataManager.Data.BestTimes[LevelManager.LevelInfo.WinableIndex].OverallTime > LevelManager.instance.CurTime;

                    LevelManager.instance.simulationMode = SimulationMode.Finished;
                    LevelManager.instance.screenManager.HandleWin(LevelManager.instance.CurTime, isNewBestTime);
                    LevelManager.instance.screenManager.UpdateTime(LevelManager.instance.CurTime, LevelManager.instance.keyPointDurations);
                    LevelManager.instance.screenManager.UpdateMode(LevelManager.instance.simulationMode);
                }
            }
        }
    }

    /// <summary>
    /// Handles when a drone fails the objective.
    /// </summary>
    /// <param name="droneIndex">The drone which failed.</param>
    /// <param name="failureMessage">The message to display describing the reason the objective was failed.</param>
    public static void HandleFailure(int droneIndex, string failureMessage)
    {
        if (LevelManager.LevelManagerMode == LevelManagerMode.Autograder)
        {
            LevelManager.instance.autograderManager.HandleFailure();
        }

        // Do not count the failure if the drone has already finished
        else if (!(LevelManager.LevelManagerMode == LevelManagerMode.Race && LevelManager.instance.curKeyPoints[droneIndex] == LevelManager.instance.keyPoints.Length - 1))
        {
            LevelManager.instance.screenManager.HandleFailure(droneIndex, failureMessage);

            if (LevelManager.NumPlayers > 1)
            {
                LevelManager.ResetDrone(droneIndex);
            }
            else if (LevelManager.LevelManagerMode == LevelManagerMode.Race)
            {
                LevelManager.instance.failed = true;
            }
        }
    }

    /// <summary>
    /// Adds a time penalty for the entire race.
    /// </summary>
    /// <param name="penalty">The time penalty in seconds.</param>
    /// <remarks>If there are multiple drones in the race, this will penalize all drones.</remarks>
    public static void AddTimePenalty(float penalty)
    {
        if (LevelManager.LevelManagerMode != LevelManagerMode.Exploration)
        {
            LevelManager.instance.timePenalty += penalty;
        }
        else
        {
            LevelManager.instance.screenManager.ShowWarning($"Time penalty: -{penalty:F1} seconds");
        }
    }

    /// <summary>
    /// Reset a drone to its last checkpoint.
    /// </summary>
    /// <param name="droneIndex">The index of the drone to reset.</param>
    public static void ResetDrone(int droneIndex)
    {
        Transform resetLocation = LevelManager.instance.GetResetLocation(droneIndex);
        Vector3 resetPosition = resetLocation.position;
        Quaternion resetRotation = resetLocation.rotation;

        // In exploration mode, face the drone down the currently-selected cardinal course (E key).
        if (LevelManager.LevelManagerMode == LevelManagerMode.Exploration)
        {
            resetRotation = resetRotation * Quaternion.Euler(0f, 90f * LevelManager.instance.explorationHeadingIndex, 0f);
        }

        // Stop physics first
        Rigidbody droneRigidBody = LevelManager.instance.players[droneIndex].GetComponent<Rigidbody>();
        droneRigidBody.linearVelocity = Vector3.zero;
        droneRigidBody.angularVelocity = Vector3.zero;

        // Use physics-aware movement methods
        droneRigidBody.MovePosition(resetPosition);
        droneRigidBody.MoveRotation(resetRotation);

        // Backup direct transform setting
        LevelManager.instance.players[droneIndex].transform.position = resetPosition;
        LevelManager.instance.players[droneIndex].transform.rotation = resetRotation;

        // Repair drone crash system (restores full health, reattaches all parts)
        CrashSystem crashSystem = LevelManager.instance.players[droneIndex].GetComponentInChildren<CrashSystem>();
        if (crashSystem != null)
        {
            crashSystem.Repair();
        }
    }

    /// <summary>
    /// Reduce the speed of the drone to half.
    /// </summary>
    /// <param name="droneIndex"> The index of the drone to slow down.</param>
    public static void SlowDown(int droneIndex, float maxSpeed)
    {
        // Slow the speed of the drone if its above the specified limit
        Rigidbody droneRigidBody = LevelManager.instance.players[droneIndex].GetComponent<Rigidbody>();
        if (droneRigidBody.linearVelocity.magnitude > maxSpeed) 
        {
            droneRigidBody.linearVelocity = droneRigidBody.linearVelocity * 0.5f;
        }
    }

    /// <summary>
    /// Notifies the LevelManager that number of connected Python script(s) have changed.
    /// </summary>
    public static void UpdateConnectedPrograms()
    {
        // We cannot update the screen manager immediately since this may not be the main thread,
        // so we instead wait until the next call to Update
        LevelManager.instance.wasConnectedProgramsChanged = true;
    }

    /// <summary>
    /// Returns a drone in the current level.
    /// </summary>
    /// <param name="index">The index of the drone to return.</param>
    /// <returns>The drone with the specified index.</returns>
    public static Drone GetDrone(int index = 0)
    {
        return LevelManager.instance.players[index];
    }

    /// <summary>
    /// Move to the next autograder level.
    /// </summary>
    public static void NextAutograderLevel()
    {
        if (LevelManager.LevelManagerMode != LevelManagerMode.Autograder)
        {
            Debug.LogError("[NextAutograderLevel]: this method should only be called in when the LevelManager is in Autograder mode.");
            return;
        }

        LevelManager.cachedPythonInterface = LevelManager.instance.pythonInterface;
        LevelManager.autograderBuildIndex++;
        SceneManager.LoadScene(LevelManager.autograderBuildIndex, LoadSceneMode.Single);

    }

    /// <summary>
    /// Finish the autograder for the current lab and display the autograder summary.
    /// </summary>
    public static void FinishAutograder()
    {
        LevelManager.instance.SetTimeScale(1.0f);
        LevelManager.instance.pythonInterface.HandleExit();
        LevelManager.cachedPythonInterface = null;
        SceneManager.LoadScene(AutograderManager.AutograderSummaryBuildIndex, LoadSceneMode.Single);
    }
    #endregion

    /// <summary>
    /// A static reference to the current LevelManager (there is only ever one at a time).
    /// </summary>
    private static LevelManager instance;

    /// <summary>
    /// A reference to the python interface carried over from the previous level.
    /// </summary>
    private static PythonInterface cachedPythonInterface = null;

    /// <summary>
    /// The build index of the current autograder level.
    /// </summary>
    private static int autograderBuildIndex;

    /// <summary>
    /// Encapsulates the interaction with Python scripts.
    /// </summary>
    private PythonInterface pythonInterface;

    /// <summary>
    /// The autograder manager for the current level, if relevant.
    /// </summary>
    private AutograderManager autograderManager;

    /// <summary>
    /// The object managing the 2D screen content.
    /// </summary>
    private ScreenManager screenManager;

    /// <summary>
    /// The drones in the current simulation.
    /// </summary>
    private Drone[] players;

    /// <summary>
    /// The current simulation mode.
    /// </summary>
    private SimulationMode simulationMode;

    /// <summary>
    /// The key points in the current level.
    /// </summary>
    private KeyPoint[] keyPoints;

    /// <summary>
    /// The most recent key point which each drone passed.
    /// </summary>
    private int[] curKeyPoints;

    /// <summary>
    /// In exploration mode, how many 90-degree turns the spawn heading has been rotated by (E key).
    /// Used to face the drone down each of the four cardinal courses in turn.
    /// </summary>
    private int explorationHeadingIndex = 0;

    /// <summary>
    /// True if the level has been failed.
    /// </summary>
    private bool failed;

    /// <summary>
    /// The time at which the race began.
    /// </summary>
    private float startTime;

    /// <summary>
    /// The total time penalty in seconds added to the level.
    /// </summary>
    private float timePenalty;

    /// <summary>
    /// The time in seconds which drone 0 spends towards each key point after passing the previous key point, indexed by key point.
    /// </summary>
    private float[] keyPointDurations;

    /// <summary>
    /// The total time in seconds which it took drone 0 to complete the race.
    /// </summary>
    private float totalDuration;

    /// <summary>
    /// The time in seconds since the start of the race at which drone 0 passed the previous key point.
    /// </summary>
    private float prevKeyPointTime;

    /// <summary>
    /// True when the number of Python programs connected to the sync client changed since the last call to Update.
    /// </summary>
    private bool wasConnectedProgramsChanged;

    /// <summary>
    /// The fixed camera(s) which capture the race.
    /// </summary>
    /// <remarks>These cameras are children of the LevelManager game object.</remarks>
    private Camera[] raceCameras;

    /// <summary>
    /// The index of the current active race camera.
    /// </summary>
    private int curRaceCamera;

    /// <summary>
    /// The rate at which time in the simulation progresses, independent of pausing.
    /// </summary>
    /// <remarks>This field is necessary to store the time scale during pausing, when Time.timeScale is set to 0.</remarks>
    private float timeScale;

    /// <summary>
    /// The time in seconds since the race began, accounting for pausing and time scale changes.
    /// </summary>
    private float CurTime
    {
        get
        {
            // Time.time already accounts for changes in the time scale
            return Time.time - this.startTime + this.timePenalty;
        }
    }

    /// <summary>
    /// The number of checkpoints in the current level.
    /// </summary>
    private int NumCheckpoints
    {
        get
        {
            return Math.Max(this.keyPoints.Length - 2, 0);
        }
    }

    private void Awake()
    {
        // If the level info has a negative build index, it was never set, meaning we did not start from the main menu
        // Thus, we should return directly to the main menu
        if (LevelManager.LevelInfo.BuildIndex < 0)
        {
            SceneManager.LoadScene(LevelCollection.MainMenuBuildIndex, LoadSceneMode.Single);
        }

        LevelManager.instance = this;
        this.simulationMode = LevelManager.LevelManagerMode == LevelManagerMode.Exploration ? SimulationMode.DefaultFlight : SimulationMode.Wait;

        this.raceCameras = this.GetComponentsInChildrenOrdered<Camera>();
    }

    private void Start()
    {
        this.FindKeyPoints();
        this.SpawnPlayers();  // Depends on FindKeyPoints to find the start keypoint
        this.SetTimeScale(LaunchOptions.Current.TimeScale);  // Depends on SpawnPlayers to create the screen manager

        // Automated runs (-uavsim-diagnostics): record the drone's path for test tooling
        if (!string.IsNullOrEmpty(LaunchOptions.Current.DiagnosticsPath))
        {
            this.gameObject.AddComponent<RunDiagnostics>();
        }

        switch (LevelManager.LevelManagerMode)
        {
            case LevelManagerMode.Exploration:
                if (LevelManager.LevelInfo.HelpMessage != null)
                {
                    this.screenManager.ShowMessage(LevelManager.LevelInfo.HelpMessage, Color.white);
                }
                break;

            case LevelManagerMode.Autograder:
                this.autograderManager = GetComponentInChildren<AutograderManager>();

                // First autograder trial for level: set build index, wait for user to start
                if (LevelManager.cachedPythonInterface == null)
                {
                    LevelManager.autograderBuildIndex = LevelManager.LevelInfo.AutograderBuildIndex;
                    AutograderManager.ResetAutograder();
                    this.screenManager.ShowMessage("To begin the autograder, connect a Python program and press START (or enter).", Color.white);
                }

                // Not the first autograder trial for level: load python interface from cache, automatically start
                else
                {
                    this.pythonInterface = LevelManager.cachedPythonInterface;
                    this.screenManager.UpdateConnectedPrograms(this.pythonInterface.ConnectedPrograms);
                    this.HandleStart();
                }
                break;

            case LevelManagerMode.Race:
                this.keyPointDurations = new float[this.keyPoints.Length];
                this.screenManager.UpdateTime(0.0f, this.keyPointDurations);
                break;
        }
        
        if (this.pythonInterface == null)
        {
            this.pythonInterface = new PythonInterface();
            this.screenManager.UpdateConnectedPrograms(this.pythonInterface.ConnectedPrograms);
        }
    }

    private void Update()
    {
        switch (this.simulationMode)
        {
            case SimulationMode.DefaultFlight:
                foreach (Drone player in this.players)
                {
                    player.DefaultFlightUpdate();
                }
                break;

            case SimulationMode.UserProgram:
                this.pythonInterface.HandleUpdate();
                if (LevelManager.LevelManagerMode == LevelManagerMode.Race && !LevelManager.instance.failed && this.curKeyPoints[0] < this.keyPoints.Length - 1)
                {
                    this.keyPointDurations[this.curKeyPoints[0] + 1] = this.CurTime - this.prevKeyPointTime;
                    this.screenManager.UpdateTime(this.CurTime, this.keyPointDurations);
                }
                break;
        }

        // Handle START and BACK buttons
        if (Controller.IsDown(Controller.Button.START) && Controller.IsDown(Controller.Button.BACK))
        {
            this.HandleRestart();
        }
        else if (Controller.WasPressed(Controller.Button.START))
        {
            this.HandleStart();
        }
        else if (Controller.WasPressed(Controller.Button.BACK))
        {
            this.HandleBack();
        }

        // Handle timeScale change on alt keys
        if (Input.GetKeyDown(KeyCode.LeftAlt))
        {
            this.ScaleTimeScale(0.5f);
        }
        else if (Input.GetKeyDown(KeyCode.RightAlt) || Input.GetKeyDown(KeyCode.AltGr))
        {
            this.ScaleTimeScale(2);
        }

        // Handle exit on escape key
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            this.HandleExit();
        }

        if (this.wasConnectedProgramsChanged)
        {
            this.screenManager.UpdateConnectedPrograms(this.pythonInterface.ConnectedPrograms);
            if (this.pythonInterface.ConnectedPrograms.Length == 0)
            {
                // If the user forcibly exits all programs, this is equivalent to pressing back
                this.HandleBack();
            }
            this.wasConnectedProgramsChanged = false; // TODO: there is probably a data race here

            // Automated runs (-uavsim-autostart): start as soon as a program connects, as if START was pressed
            if (LaunchOptions.Current.AutoStart && this.pythonInterface.ConnectedPrograms.Length > 0 && this.simulationMode != SimulationMode.UserProgram)
            {
                this.HandleStart();
            }
        }

        // In exploration mode, skip between checkpoints on tab key
        if (Input.GetKeyDown(KeyCode.Tab))
        {
            if (LevelManager.LevelManagerMode == LevelManagerMode.Exploration)
            {
                this.curKeyPoints[0] = Math.Min(this.curKeyPoints[0] + 1, this.NumCheckpoints);
                LevelManager.ResetDrone(0);
            }
            else if (LevelManager.LevelManagerMode == LevelManagerMode.Race)
            {
                this.screenManager.ShowWarning("Checkpoint skipping (TAB key) is only available in exploration mode.");
            }
        }

        // In exploration mode, reset to current checkpoint on Caps Lock key
        if (Input.GetKeyDown(KeyCode.CapsLock))
        {
            if (LevelManager.LevelManagerMode == LevelManagerMode.Exploration)
            {
                LevelManager.ResetDrone(0);
            }
            else
            {
                this.screenManager.ShowWarning("Checkpoint reset (CAPS LOCK key) is only available in exploration mode.");
            }
        }

        // In exploration mode, rotate the spawn heading 90 degrees on E key to face the next cardinal course
        if (Input.GetKeyDown(KeyCode.E))
        {
            if (LevelManager.LevelManagerMode == LevelManagerMode.Exploration)
            {
                this.explorationHeadingIndex = (this.explorationHeadingIndex + 1) % 4;
                LevelManager.ResetDrone(0);
            }
            else
            {
                this.screenManager.ShowWarning("Rotating the drone (E key) is only available in exploration mode.");
            }
        }

        // Manage race-specific inputs
        if (LevelManager.NumPlayers > 1)
        {
            this.ManageRaceInputs();
        }
    }

    private void OnApplicationQuit()
    {
        this.UpdateBestTimes();
        this.pythonInterface?.HandleExit();
    }

    private void OnDestroy()
    {
        // Release the UDP ports whenever the level unloads, unless the autograder is carrying this
        // interface into its next tier (NextAutograderLevel caches it first). HandleExit runs once.
        if (this.pythonInterface != null && this.pythonInterface != LevelManager.cachedPythonInterface)
        {
            this.pythonInterface.HandleExit();
        }
    }


    /// <summary>
    /// Gets the location at which a certain drone should be spawned.
    /// </summary>
    /// <param name="droneIndex">The index of the drone to spawn.</param>
    /// <returns>The (position, rotation) at which the drone should be spawned.</returns>
    private (Vector3, Quaternion) GetSpawnLocation(int droneIndex)
    {
        // Calculate position offset if there are multiple drones.
        Vector3 offset = Vector3.zero;
        switch (LevelManager.NumPlayers)
        {
            case 2:
                offset = this.twoDroneSpawnOffsets[droneIndex];
                break;
            case 3:
                offset = this.threeDroneSpawnOffsets[droneIndex];
                break;
            case 4:
                offset = this.fourDroneSpawnOffsets[droneIndex];
                break;
        }

        Transform start = this.keyPoints[0].transform;
        return (start.position + offset + Vector3.up * LevelManager.spawnClearance, start.rotation);
    }

    /// <summary>
    /// Gets the location to which a certain drone should be reset.
    /// </summary>
    /// <param name="droneIndex">The index of the drone to reset.</param>
    /// <returns>The transform of the key point at which the drone should be reset.</returns>
    private Transform GetResetLocation(int droneIndex)
    {
        return this.keyPoints[this.curKeyPoints[droneIndex]].transform;
    }

    /// <summary>
    /// Handle keyboard inputs used during a race.
    /// </summary>
    private void ManageRaceInputs()
    {
        int prevRaceCamera = this.curRaceCamera;

        if (Input.GetKeyDown(KeyCode.LeftArrow))
        {
            this.curRaceCamera += this.raceCameras.Length - 1;
        }
        else if (Input.GetKeyDown(KeyCode.RightArrow))
        {
            this.curRaceCamera++;
        }
        else if (Input.GetKeyDown(KeyCode.UpArrow))
        {
            this.curRaceCamera = 0;
        }
        else if (Input.GetKeyDown(KeyCode.DownArrow))
        {
            this.curRaceCamera = this.raceCameras.Length - 1;
        }
        this.curRaceCamera %= this.raceCameras.Length;

        for (int i = 0; i < this.raceCameras.Length; i++)
        {
            if (Input.GetKeyDown(KeyCode.Alpha1 + i))
            {
                if (Input.GetKey(KeyCode.R))
                {
                    LevelManager.ResetDrone(i);
                }
                else
                {
                    this.curRaceCamera = i;
                    break;
                }
            }
        }

        if (prevRaceCamera != this.curRaceCamera)
        {
            this.raceCameras[prevRaceCamera].enabled = false;
            this.raceCameras[this.curRaceCamera].enabled = true;
        }
    }

    /// <summary>
    /// Spawns the correct number of players and creates the corresponding screen manager.
    /// </summary>
    private void SpawnPlayers()
    {
        this.players = new Drone[LevelManager.NumPlayers];

        // If there is only one player, spawn a single drone and create a HUD as the screen manager
        if (LevelManager.NumPlayers == 1)
        {
            (Vector3 spawnPosition, Quaternion spawnRotation) = this.GetSpawnLocation(0);
            this.players[0] = GameObject.Instantiate(this.playerPrefab, spawnPosition, spawnRotation).GetComponentInChildren<Drone>();
            this.players[0].SetIndex(0);
    
            Hud hud = GameObject.Instantiate(this.hudPrefab).GetComponent<Hud>();
            this.players[0].GetComponentInChildren<Drone>().Hud = hud;
            this.screenManager = hud;

            if (LevelManager.LevelManagerMode == LevelManagerMode.Autograder && AutograderManager.LevelInfo.DefaultCameraIndex != 0)
            {
                this.players[0].SetCamera(AutograderManager.LevelInfo.DefaultCameraIndex);
            }
        }

        // If there are multiple players, spawn multiple drones and create a RaceScreen as the screen manager
        else
        {
            RenderTexture[] playerCameraTextures = new RenderTexture[LevelManager.NumPlayers];
            RenderTextureDescriptor textureDescriptor = new RenderTextureDescriptor(LevelManager.raceScreenTextureDimensions[0], LevelManager.raceScreenTextureDimensions[1]);
            for (int i = 0; i < LevelManager.NumPlayers; i++)
            {
                (Vector3 spawnPosition, Quaternion spawnRotation) = this.GetSpawnLocation(i);
                this.players[i] = GameObject.Instantiate(this.playerPrefab, spawnPosition, spawnRotation).GetComponentInChildren<Drone>();
                this.players[i].SetIndex(i);
                playerCameraTextures[i] = new RenderTexture(textureDescriptor);
                this.players[i].SetPlayerCameraFeatures(playerCameraTextures[i], false);
            }

            // Create a render texture for the race cameras
            RenderTexture raceCameraTexture = new RenderTexture(textureDescriptor);
            foreach(Camera raceCamera in this.raceCameras)
            {
                raceCamera.targetTexture = raceCameraTexture;
            }

            // Start with only the first race camera enabled
            if (this.raceCameras.Length > 0)
            {
                this.raceCameras[0].enabled = true;
                this.curRaceCamera = 0;
            }
            for (int i = 1; i < this.raceCameras.Length; i++)
            {
                this.raceCameras[i].enabled = false;
            }

            RaceScreen raceScreen = GameObject.Instantiate(this.raceScreenPrefab).GetComponent<RaceScreen>();
            raceScreen.SetCameras(playerCameraTextures, raceCameraTexture);
            this.screenManager = raceScreen;
        }
        this.screenManager.UpdateMode(this.simulationMode);
    }

    /// <summary>
    /// Handles when the user presses the START button.
    /// </summary>
    private void HandleStart()
    {
        this.HandleUnpause();
        if (this.simulationMode != SimulationMode.UserProgram)
        {
            if (this.pythonInterface.ConnectedPrograms.Length > 0)
            {
                this.simulationMode = SimulationMode.UserProgram;
                this.pythonInterface.HandleStart();
                this.screenManager.UpdateMode(this.simulationMode);

                if (this.startTime == 0)
                {
                    this.startTime = Time.time;
                }

                if (LevelManager.LevelManagerMode == LevelManagerMode.Autograder)
                {
                    this.screenManager.ShowMessage(string.Empty, Color.white);
                    this.autograderManager.HandleStart((IAutograderHud)this.screenManager);
                }
            }
            else
            {
                this.screenManager.ShowWarning("You must connect a Python program before entering User Program mode.");
            }
        }
    }

    /// <summary>
    /// Handles when the user presses the BACK button.
    /// </summary>
    private void HandleBack()
    {
        if (LevelManager.LevelManagerMode == LevelManagerMode.Race)
        {
            this.TogglePause();
        }
        else if (this.simulationMode == SimulationMode.UserProgram)
        {
            this.simulationMode = SimulationMode.DefaultFlight;
            foreach (Drone player in this.players)
            {
                player.DefaultFlightStart();
            }
            this.screenManager.UpdateMode(this.simulationMode);
        }
    }

    /// <summary>
    /// Handles when the user restarts the current level (START + BACK).
    /// </summary>
    private void HandleRestart()
    {
        // Reload current level with the ReloadBuffer
        this.pythonInterface.HandleExit();
        ReloadBuffer.BuildIndexToReload = SceneManager.GetActiveScene().buildIndex;
        SceneManager.LoadScene(ReloadBuffer.BuildIndex, LoadSceneMode.Single);
    }

    /// <summary>
    /// Handles when the user exits to the main menu (escape).
    /// </summary>
    private void HandleExit()
    {
        this.SetTimeScale(1.0f);
        this.UpdateBestTimes();
        this.pythonInterface.HandleExit();
        LevelManager.cachedPythonInterface = null;
        AutograderManager.ResetAutograder();
        SceneManager.LoadScene(LevelCollection.MainMenuBuildIndex, LoadSceneMode.Single);
    }

    /// <summary>
    /// Toggles whether the game is paused (BACK in evaluation mode).
    /// </summary>
    private void TogglePause()
    {
        if (Time.timeScale > 0)
        {
            Time.timeScale = 0;
            this.screenManager.SetPause(true);
        }
        else
        {
            Time.timeScale = this.timeScale;
            this.screenManager.SetPause(false);
        }
    }

    /// <summary>
    /// Unpauses the game if it is currently paused.
    /// </summary>
    private void HandleUnpause()
    {
        if (Time.timeScale == 0)
        {
            Time.timeScale = this.timeScale;
            this.screenManager.SetPause(false);
        }
    }

    /// <summary>
    /// Adjust the current time scale by a multiplicative factor.
    /// </summary>
    /// <param name="scaleFactor">The number with which to multiply the current time scale.</param>
    private void ScaleTimeScale(float scaleFactor)
    {
        this.SetTimeScale(Mathf.Max(Mathf.Min(Time.timeScale * scaleFactor, 1.0f), LevelManager.minTimeScale));
    }

    /// <summary>
    /// Set the current time scale, the rate at which time progresses.
    /// </summary>
    /// <param name="timeScale">The new value for the time scale.</param>
    private void SetTimeScale(float timeScale)
    {
        this.timeScale = timeScale;
        Time.timeScale = timeScale;
        Time.fixedDeltaTime = Settings.DefaultFixedDeltaTime * timeScale;

        if (timeScale > 0)
        {
            this.screenManager.UpdateTimeScale(timeScale);
        }
    }

    /// <summary>
    /// Initializes keyPoints and curKeyPoint by finding the key points in the level.
    /// </summary>
    private void FindKeyPoints()
    {
        this.keyPoints = FindObjectsByType<KeyPoint>();
        Array.Sort(this.keyPoints);

        // If the level does not have a start key point, create and add a default one.
        // Spawn slightly above the ground so the drone rests level instead of
        // interpenetrating the floor (see defaultSpawnHeight).
        Vector3 defaultStartPosition = new Vector3(0, LevelManager.defaultSpawnHeight, 0);
        if (this.keyPoints.Length == 0)
        {
            this.keyPoints = new KeyPoint[] { GameObject.Instantiate(this.defaultStart, defaultStartPosition, Quaternion.identity).GetComponent<KeyPoint>() };
        }
        else if (this.keyPoints[0].Type != KeyPoint.KeyPointType.Start)
        {
            KeyPoint start = GameObject.Instantiate(this.defaultStart, defaultStartPosition, Quaternion.identity).GetComponent<KeyPoint>();
            KeyPoint[] existingKeyPoints = this.keyPoints;

            this.keyPoints = new KeyPoint[this.keyPoints.Length + 1];
            this.keyPoints[0] = start;
            Array.ConstrainedCopy(existingKeyPoints, 0, this.keyPoints, 1, existingKeyPoints.Length);
        }

        this.curKeyPoints = new int[LevelManager.NumPlayers];

        // Verify that the number of checkpoints listed in the level info is correct
        if (LevelManager.LevelManagerMode != LevelManagerMode.Autograder && LevelManager.LevelInfo.NumCheckpoints != this.NumCheckpoints)
        {
            Debug.LogError($"Incorrect number of checkpoints found for level [{LevelManager.LevelInfo.DisplayName}]: " +
                $"Expected [{LevelManager.LevelInfo.NumCheckpoints}], but found [{this.NumCheckpoints}].");

            LevelManager.LevelInfo.NumCheckpoints = this.NumCheckpoints;
        }
    }

    /// <summary>
    /// Update the level's saved best times with the current times, if necessary.
    /// </summary>
    private void UpdateBestTimes()
    {
        if (LevelManager.LevelManagerMode == LevelManagerMode.Race &&
            LevelManager.NumPlayers == 1 &&
            this.curKeyPoints[0] > 0 &&
            !Settings.CheatMode)
        {
            BestTimeInfo bestTimeInfo = SavedDataManager.Data.BestTimes[LevelManager.LevelInfo.WinableIndex];

            // Update overall time if we finished the level
            if (this.curKeyPoints[0] == this.keyPoints.Length - 1)
            {
                bestTimeInfo.OverallTime = Mathf.Min(bestTimeInfo.OverallTime, this.totalDuration);
            }

            // Update the times for the checkpoints we completed
            for (int i = 0; i < this.curKeyPoints[0]; i++)
            {
                bestTimeInfo.CheckpointTimes[i] = Mathf.Min(bestTimeInfo.CheckpointTimes[i], this.keyPointDurations[i + 1]);
            }

            SavedDataManager.Save();
        }
    }
}
