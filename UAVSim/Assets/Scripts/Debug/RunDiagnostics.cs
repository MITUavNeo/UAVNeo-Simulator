using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

/// <summary>
/// Records an automated run (for scenario test tooling): one CSV row per frame with the drone's pose,
/// key point and flight state, plus screenshots every few seconds. LevelManager adds this component
/// only when the player was started with -uavsim-diagnostics PATH.
/// </summary>
/// <remarks>
/// Columns: time, frame, x, y, z, yaw, key_point, armed, mode. Screenshots
/// (-uavsim-screenshot-interval SECONDS) go next to the CSV as shot_NNNN_&lt;time&gt;s.png.
/// </remarks>
public class RunDiagnostics : MonoBehaviour
{
    private StreamWriter writer;
    private string screenshotFolder;
    private float nextScreenshot;
    private int screenshotCount;

    private void Start()
    {
        string path = Path.GetFullPath(LaunchOptions.Current.DiagnosticsPath);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        // Append, so a level reload (autograder retry) adds to the same run
        bool isNew = !File.Exists(path);
        // AutoFlush: the run usually ends by killing the player, so nothing may stay buffered
        this.writer = new StreamWriter(path, true, new UTF8Encoding(false)) { AutoFlush = true };
        if (isNew)
        {
            this.writer.WriteLine("time,frame,x,y,z,yaw,key_point,armed,mode");
        }
        this.screenshotFolder = Path.GetDirectoryName(path);
        this.nextScreenshot = LaunchOptions.Current.ScreenshotInterval;
        Debug.Log($"RunDiagnostics: writing [{path}]");
    }

    private void LateUpdate()
    {
        Drone drone = LevelManager.GetDrone(0);
        if (drone == null || this.writer == null)
        {
            return;
        }

        Transform pose = drone.transform;
        Flight flight = drone.GetComponent<Flight>();
        this.writer.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0:F3},{1},{2:F3},{3:F3},{4:F3},{5:F1},{6},{7},{8}",
            Time.timeSinceLevelLoad, Time.frameCount, pose.position.x, pose.position.y, pose.position.z, pose.eulerAngles.y,
            LevelManager.CurrentKeyPoint(0), flight != null && flight.IsArmed ? 1 : 0, LevelManager.LevelManagerMode));

        float interval = LaunchOptions.Current.ScreenshotInterval;
        if (interval > 0 && Time.timeSinceLevelLoad >= this.nextScreenshot)
        {
            this.nextScreenshot += interval;
            string file = Path.Combine(this.screenshotFolder,
                string.Format(CultureInfo.InvariantCulture, "shot_{0:D4}_{1:F0}s.png", this.screenshotCount++, Time.timeSinceLevelLoad));
            ScreenCapture.CaptureScreenshot(file);
        }
    }

    private void OnDestroy()
    {
        if (this.writer != null)
        {
            this.writer.Flush();
            this.writer.Dispose();
            this.writer = null;
        }
    }
}
