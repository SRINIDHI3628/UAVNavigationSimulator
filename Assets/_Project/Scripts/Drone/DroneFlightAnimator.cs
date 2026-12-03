using UnityEngine;

public class DroneFlightAnimator : MonoBehaviour
{
    [Header("Visual Motion")]
    [SerializeField] private Transform visualRoot;
    [SerializeField] private float maximumTilt = 18f;
    [SerializeField] private float hoverAmplitude = 0.06f;
    [SerializeField] private float hoverFrequency = 2.2f;
    [SerializeField] private float visualSmoothness = 8f;

    private Rigidbody droneRigidbody;
    private PathFollower pathFollower;
    private Vector3 lastPosition;
    private Quaternion lastRotation;
    private Vector3 visualBasePosition;
    private Quaternion visualBaseRotation;
    private Vector3 smoothedVelocity;
    private bool createdVisualRoot;

    private void Awake()
    {
        droneRigidbody = GetComponent<Rigidbody>();
        pathFollower = GetComponent<PathFollower>();
        lastPosition = transform.position;
        lastRotation = transform.rotation;
        EnsureVisualRoot();
    }

    private void LateUpdate()
    {
        if (visualRoot == null)
        {
            return;
        }

        float deltaTime = Mathf.Max(Time.deltaTime, 0.0001f);
        Vector3 displacementVelocity = (transform.position - lastPosition) / deltaTime;
        Vector3 velocity = displacementVelocity;

        if (pathFollower != null && pathFollower.CurrentVelocity.sqrMagnitude > 0.01f)
        {
            velocity = pathFollower.CurrentVelocity;
        }
        else if (droneRigidbody != null && droneRigidbody.linearVelocity.sqrMagnitude > 0.01f)
        {
            velocity = droneRigidbody.linearVelocity;
        }

        float velocityBlend = 1f - Mathf.Exp(-visualSmoothness * deltaTime);
        smoothedVelocity = Vector3.Lerp(smoothedVelocity, velocity, velocityBlend);
        velocity = smoothedVelocity;
        Vector3 localVelocity = transform.InverseTransformDirection(velocity);
        float yawDelta = Mathf.DeltaAngle(lastRotation.eulerAngles.y, transform.eulerAngles.y);
        float yawRate = yawDelta / deltaTime;

        float targetPitch = Mathf.Clamp(-localVelocity.z * 2.2f, -maximumTilt, maximumTilt);
        float targetRoll = Mathf.Clamp(
            -localVelocity.x * 2.2f + yawRate * 0.08f,
            -maximumTilt,
            maximumTilt);

        bool isHovering = pathFollower == null || pathFollower.IsFlying || velocity.sqrMagnitude < 0.4f;
        float hoverOffset = isHovering
            ? Mathf.Sin(Time.time * hoverFrequency) * hoverAmplitude
            : 0f;

        Vector3 targetPosition = visualBasePosition + Vector3.up * hoverOffset;
        Quaternion targetRotation = visualBaseRotation * Quaternion.Euler(targetPitch, 0f, targetRoll);

        float blend = 1f - Mathf.Exp(-visualSmoothness * deltaTime);
        visualRoot.localPosition = Vector3.Lerp(visualRoot.localPosition, targetPosition, blend);
        visualRoot.localRotation = Quaternion.Slerp(visualRoot.localRotation, targetRotation, blend);

        lastPosition = transform.position;
        lastRotation = transform.rotation;
    }

    private void EnsureVisualRoot()
    {
        if (visualRoot != null)
        {
            visualBasePosition = visualRoot.localPosition;
            visualBaseRotation = visualRoot.localRotation;
            return;
        }

        Transform existing = transform.Find("DroneVisualRoot");
        if (existing != null)
        {
            visualRoot = existing;
        }
        else
        {
            GameObject rootObject = new GameObject("DroneVisualRoot");
            visualRoot = rootObject.transform;
            visualRoot.SetParent(transform, false);
            createdVisualRoot = true;

            Transform[] children = new Transform[transform.childCount];
            for (int i = 0; i < transform.childCount; i++)
            {
                children[i] = transform.GetChild(i);
            }

            for (int i = 0; i < children.Length; i++)
            {
                if (children[i] != visualRoot)
                {
                    children[i].SetParent(visualRoot, false);
                }
            }
        }

        visualBasePosition = visualRoot.localPosition;
        visualBaseRotation = visualRoot.localRotation;
    }

    private void OnDestroy()
    {
        if (createdVisualRoot && visualRoot != null && !Application.isPlaying)
        {
            DestroyImmediate(visualRoot.gameObject);
        }
    }
}
