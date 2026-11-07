using UnityEngine;

public class MoveBackAndForth8Directions : MonoBehaviour
{
    public enum Direction8
    {
        North,      // (0, 0, 1)
        South,      // (0, 0, -1)
        East,       // (1, 0, 0)
        West,       // (-1, 0, 0)
        NorthEast,  // (1, 0, 1)
        NorthWest,  // (-1, 0, 1)
        SouthEast,  // (1, 0, -1)
        SouthWest   // (-1, 0, -1)
    }

    [Header("Movement Settings")]
    [Tooltip("Choose one of the 8 directions.")]
    public Direction8 moveDirection = Direction8.East;

    [Tooltip("Distance to move back and forth (in Unity units/feet).")]
    public float distance = 5.0f;

    [Tooltip("Speed of movement.")]
    public float speed = 2.0f;

    private Vector3 startPosition;
    private Vector3 targetDirectionVector;

    void Start()
    {
        startPosition = transform.position;
        targetDirectionVector = GetDirectionVector(moveDirection);
    }

    void Update()
    {
        // Use Mathf.PingPong to smoothly move back and forth between 0 and distance
        float offset = Mathf.PingPong(Time.time * speed, distance);
        transform.position = startPosition + (targetDirectionVector * offset);
    }

    private Vector3 GetDirectionVector(Direction8 dir)
    {
        switch (dir)
        {
            case Direction8.North: return new Vector3(0, 0, 1).normalized;
            case Direction8.South: return new Vector3(0, 0, -1).normalized;
            case Direction8.East: return new Vector3(1, 0, 0).normalized;
            case Direction8.West: return new Vector3(-1, 0, 0).normalized;
            case Direction8.NorthEast: return new Vector3(1, 0, 1).normalized;
            case Direction8.NorthWest: return new Vector3(-1, 0, 1).normalized;
            case Direction8.SouthEast: return new Vector3(1, 0, -1).normalized;
            case Direction8.SouthWest: return new Vector3(-1, 0, -1).normalized;
            default: return Vector3.forward;
        }
    }
}