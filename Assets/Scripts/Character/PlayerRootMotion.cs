using UnityEngine;

[RequireComponent(typeof(Animator))]
public class PlayerRootMotion : MonoBehaviour
{
    private Animator animator;
    private PlayerController player;

    private void Awake()
    {
        animator = GetComponent<Animator>();
        player = GetComponentInParent<PlayerController>();
        
        animator.applyRootMotion = true;
	}

    private void OnAnimatorMove()
    {
		player?.ApplyParkourRootMotion(animator.deltaPosition);
	}

	private void OnAnimatorIK(int layerIndex)
	{
		player?.ApplyParkourIK();
	}
}
