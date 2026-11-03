using UnityEngine;

// Both slash states release the input lock on their actual Animator exit,
// keeping it in sync with clip speed and interruptions such as death or jumping.
public sealed class PlayerAttackState : StateMachineBehaviour
{
    public override void OnStateExit(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
    {
        if (animator.TryGetComponent<Player>(out var player))
        {
            player.FinishAttack();
        }
    }
}
