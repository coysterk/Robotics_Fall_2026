using System.Collections.Generic;
using UnityEngine;

public class CameraFollowPath : MonoBehaviour
{
    [Header("Targets")]
    [Tooltip("The object the camera will always look at.")]
    public Transform centerTarget;

    [Tooltip("The list of checkpoints the camera will move through.")]
    public List<Transform> checkpoints;

    [Header("Movement Settings")]
    [Tooltip("How fast the camera moves between checkpoints.")]
    public float movementSpeed = 5.0f;

    [Tooltip("How close the camera needs to get to a checkpoint before moving to the next one.")]
    public float arrivalDistance = 0.2f;

    [Tooltip("Should the camera loop back to the first checkpoint after reaching the last one?")]
    public bool loopPath = true;

    private int currentCheckpointIndex = 0;
    private bool isPathComplete = false;

    void Start()
    {
        // Validation checks to avoid errors in the console
        if (checkpoints == null || checkpoints.Count == 0)
        {
            Debug.LogError("CameraFollowPath: No checkpoints assigned!", this);
            enabled = false;
            return;
        }

        if (centerTarget == null)
        {
            Debug.LogError("CameraFollowPath: No center target assigned!", this);
            enabled = false;
            return;
        }

        // Snap immediately to the first checkpoint position
        transform.position = checkpoints[currentCheckpointIndex].position;
    }

    void LateUpdate()
    {
        // LateUpdate is best practice for camera scripts to avoid stuttering
        if (isPathComplete) return;

        MoveTowardsCheckpoint();
        LookAtTarget();
    }

    private void MoveTowardsCheckpoint()
    {
        Transform targetCheckpoint = checkpoints[currentCheckpointIndex];

        // Move smoothly towards the current checkpoint position
        transform.position = Vector3.Lerp(
            transform.position,
            targetCheckpoint.position,
            movementSpeed * Time.deltaTime
        );

        // Check if the camera is close enough to the current checkpoint
        if (Vector3.Distance(transform.position, targetCheckpoint.position) < arrivalDistance)
        {
            SetNextCheckpoint();
        }
    }

    private void SetNextCheckpoint()
    {
        currentCheckpointIndex++;

        // Handle path looping or completion
        if (currentCheckpointIndex >= checkpoints.Count)
        {
            if (loopPath)
            {
                currentCheckpointIndex = 0;
            }
            else
            {
                isPathComplete = true;
                currentCheckpointIndex = checkpoints.Count - 1; // Stay at last checkpoint
            }
        }
    }

    private void LookAtTarget()
    {
        // Calculate the rotation needed to look at the center object
        Vector3 direction = centerTarget.position - transform.position;

        if (direction != Vector3.zero)
        {
            Quaternion targetRotation = Quaternion.LookRotation(direction);
            transform.rotation = targetRotation;
        }
    }
}
