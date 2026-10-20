using UnityEngine;

public class CameraFollow2D : MonoBehaviour
{
    public Transform target;
    public float followSpeed = 10f;

    private void LateUpdate()
    {
        if (target == null)
        {
            return;
        }

        Vector3 position = transform.position;
        float blend = 1f - Mathf.Exp(-followSpeed * Time.deltaTime);
        position.x = Mathf.Lerp(position.x, target.position.x, blend);
        transform.position = position;
    }
}
