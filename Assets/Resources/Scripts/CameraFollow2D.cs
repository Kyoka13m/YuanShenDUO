using UnityEngine;

public class CameraFollow2D : MonoBehaviour
{
    public Transform target;
    public float followSpeed = 10f;
    [SerializeField] private Vector2 arenaViewSize;

    private Camera view;

    private void Awake()
    {
        view = GetComponent<Camera>();
    }

    private void LateUpdate()
    {
        if (view != null && arenaViewSize.x > 0f && arenaViewSize.y > 0f)
        {
            float size = Mathf.Max(arenaViewSize.y, arenaViewSize.x / view.aspect) * 0.5f;
            if (!Mathf.Approximately(view.orthographicSize, size))
            {
                view.orthographicSize = size;
            }
            return;
        }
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
