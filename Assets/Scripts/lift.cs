using UnityEngine;

public class lift : MonoBehaviour
{
    public Animator animator;
    public GameObject vrPlayer;

    private bool topToBottomState = true;
    private bool inMovement = false;

    // While riding, the player is moved by the lift's own movement every frame.
    // (Parenting the XR Origin to the lift distorted the rig, because the lift is rotated
    // and scaled unevenly.)
    private bool carryingPlayer = false;
    private Vector3 lastLiftPosition;



    // LateUpdate runs after the Animator has moved the lift this frame.
    void LateUpdate()
    {
        if (!carryingPlayer || vrPlayer == null) return;

        Vector3 delta = transform.position - lastLiftPosition;
        lastLiftPosition = transform.position;
        if (delta.sqrMagnitude < 1e-10f) return;

        // Move the player exactly with the platform. Not using CharacterController.Move here:
        // the platform has already moved into the player's feet this frame, and a collision
        // move would push the player down through the thin floor.
        vrPlayer.transform.position += delta;
    }

    void StartCarryingPlayer()
    {
        lastLiftPosition = transform.position;
        carryingPlayer = true;
    }

    void StopCarryingPlayer()
    {
        carryingPlayer = false;
    }

    public void StartElevator()
    {
        print("StartElevator");

        if (inMovement == false)
        {
            print("inMovement");

            if (topToBottomState)
            {
                animator.SetTrigger("ElevatorTop2BottomTrigger");
            }
            else
            {
                animator.SetTrigger("ElevatorBotton2TopTrigger");
            }

            StartCarryingPlayer();
            inMovement = true;
        }
    }

    public void OnAnimationStartEvelevator()
    {
        if (topToBottomState == false)
        {
            StopCarryingPlayer();

            topToBottomState = true;
            inMovement = false;
        }
    }

    public void OnAnimationEndEvelevator()
    {
        if (topToBottomState == true)
        {
            StopCarryingPlayer();

            topToBottomState = false;
            inMovement = false;
        }
    }
}