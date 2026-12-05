using UnityEngine;

/// <summary>
/// An autograder task in which the user must drive to a specific point.
/// </summary>
public class DestinationPoint : AutograderTask
{
    #region Set in Unity Editor
    /// <summary>
    /// If true, the task completes only when the drone crosses along this object's forward
    /// direction (a one-way checkpoint or finish line).
    /// </summary>
    [SerializeField]
    private bool oneWay = false;
    #endregion

    private void OnTriggerEnter(Collider other)
    {
        Drone drone = other.GetComponentInParent<Drone>();
        if (drone != null && (!this.oneWay || (other.attachedRigidbody != null && Vector3.Dot(other.attachedRigidbody.linearVelocity, this.transform.forward) > 0)))
        {
            AutograderManager.CompleteTask(this);
        }
    }
}
