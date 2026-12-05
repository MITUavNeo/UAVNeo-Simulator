using System;
using UnityEngine;

/// <summary>
/// A key point in a race such as a checkpoint or finish line.
/// </summary>
public class KeyPoint : MonoBehaviour, IComparable<KeyPoint>
{
    #region Set in Unity Editor
    /// <summary>
    /// The type of key point (start, checkpoint, etc.).
    /// </summary>
    [SerializeField]
    private KeyPointType type;

    /// <summary>
    /// The index of the checkpoint. Not used for finish line.
    /// </summary>
    [SerializeField]
    private int checkpointIndex = 0;

    /// <summary>
    /// If true, a crossing counts only when the drone moves along this key point's forward
    /// direction (so flying back over a checkpoint or finish line the wrong way does nothing).
    /// </summary>
    [SerializeField]
    private bool oneWay = false;
    #endregion

    #region Public Interface
    /// <summary>
    /// The types of key points in a race.
    /// </summary>
    public enum KeyPointType
    {
        Start,
        Checkpoint,
        Finish
    }

    /// <summary>
    /// The type of key point (start, checkpoint, etc.).
    /// </summary>
    public KeyPointType Type { get { return this.type; } }

    public int CompareTo(KeyPoint other)
    {
        // Ordered as start, checkpoints (by index order), finish
        if (this.Type != other.Type)
        {
            return this.Type - other.Type;
        }
        return this.checkpointIndex - other.checkpointIndex;
    }
    #endregion

    private void OnTriggerEnter(Collider other)
    {
        if (other.attachedRigidbody == null)
        {
            return;
        }

        Drone drone = other.attachedRigidbody.GetComponent<Drone>();
        if (drone != null && (!this.oneWay || Vector3.Dot(other.attachedRigidbody.linearVelocity, this.transform.forward) > 0))
        {
            switch (this.Type)
            {
                case KeyPointType.Finish:
                    LevelManager.HandleFinish(drone.Index);
                    break;

                case KeyPointType.Checkpoint:
                    LevelManager.HandleCheckpoint(drone.Index, this.checkpointIndex);
                    break;
            }
        }
    }
}
