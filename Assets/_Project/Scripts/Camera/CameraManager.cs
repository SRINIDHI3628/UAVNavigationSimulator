using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

public class CameraManager : MonoBehaviour
{
    public enum CameraMode
    {
        ThirdPerson,
        FirstPerson,
        TopDown
    }

    [Header("References")]
    [SerializeField] private DroneController drone;
    [SerializeField] private Camera thirdPersonCamera;
    [SerializeField] private Camera firstPersonCamera;
    [SerializeField] private Camera topDownCamera;
    [SerializeField] private Transform firstPersonAnchor;

    [Header("Third Person")]
    [SerializeField] private Vector3 thirdPersonOffset = new Vector3(0f, 5f, -9f);
    [SerializeField] private float followSmoothness = 8f;
    [SerializeField] private float lookHeight = 1f;

    [Header("Top Down")]
    [SerializeField] private float topDownHeight = 35f;
    [SerializeField] private float topDownOrthographicSize = 28f;
    [SerializeField] private float selectionTopDownOrthographicSize = 110f;
    [SerializeField] private float topDownMinOrthographicSize = 6f;
    [SerializeField] private float topDownMaxOrthographicSize = 200f;
    [SerializeField, Range(0.5f, 0.95f)] private float topDownZoomStep = 0.85f;

    [SerializeField] private CameraMode currentMode = CameraMode.ThirdPerson;
    private bool topDownSelectionFrame;
    private Vector3 topDownSelectionCenter;
    private float topDownSizeBeforeSelection;

    public CameraMode CurrentMode => currentMode;
    public bool IsTopDownSelectionFraming => topDownSelectionFrame;

    private void Awake()
    {
        if (drone == null)
        {
            drone = FindFirstObjectByType<DroneController>();
        }

        if (thirdPersonCamera == null)
        {
            thirdPersonCamera = FindCamera("ThirdPersonCamera");
        }
        if (firstPersonCamera == null)
        {
            firstPersonCamera = FindCamera("FirstPersonCamera");
        }
        if (topDownCamera == null)
        {
            topDownCamera = FindCamera("TopDownCamera");
        }

        if (firstPersonAnchor == null && drone != null)
        {
            firstPersonAnchor = drone.transform.Find("SensorCameraAnchor");
        }

        ApplyCameraMode();
    }

    private void Update()
    {
        if (Keyboard.current != null && Keyboard.current.cKey.wasPressedThisFrame)
        {
            CycleCamera();
        }

        HandleTopDownZoom();
    }

    private void LateUpdate()
    {
        if (drone == null)
        {
            return;
        }

        if (currentMode == CameraMode.ThirdPerson && thirdPersonCamera != null)
        {
            Vector3 desiredPosition = drone.transform.TransformPoint(thirdPersonOffset);
            float blend = 1f - Mathf.Exp(-followSmoothness * Time.deltaTime);
            thirdPersonCamera.transform.position = Vector3.Lerp(
                thirdPersonCamera.transform.position,
                desiredPosition,
                blend);
            thirdPersonCamera.transform.LookAt(drone.transform.position + Vector3.up * lookHeight);
        }
        else if (currentMode == CameraMode.FirstPerson && firstPersonCamera != null && firstPersonAnchor != null)
        {
            firstPersonCamera.transform.SetPositionAndRotation(
                firstPersonAnchor.position,
                firstPersonAnchor.rotation);
        }
        else if (currentMode == CameraMode.TopDown && topDownCamera != null)
        {
            Vector3 focus = topDownSelectionFrame
                ? topDownSelectionCenter
                : drone.transform.position;
            topDownCamera.transform.position = focus + Vector3.up * topDownHeight;
            topDownCamera.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
        }
    }

    public void CycleCamera()
    {
        currentMode = (CameraMode)(((int)currentMode + 1) % 3);
        ApplyCameraMode();
    }

    public void SetCameraMode(CameraMode mode)
    {
        currentMode = mode;
        ApplyCameraMode();
    }

    public void BeginTopDownSelectionFrame(Vector3 center)
    {
        if (!topDownSelectionFrame)
        {
            topDownSizeBeforeSelection = topDownOrthographicSize;
            topDownSelectionFrame = true;
            topDownOrthographicSize = Mathf.Clamp(
                selectionTopDownOrthographicSize,
                topDownMinOrthographicSize,
                topDownMaxOrthographicSize);
        }

        // Keep the player's current zoom when moving from the start pick to the
        // destination pick, so the top-down view never snaps back mid-selection.
        topDownSelectionCenter = center;
        SetCameraMode(CameraMode.TopDown);
    }

    public void EndTopDownSelectionFrame()
    {
        topDownSelectionFrame = false;
        if (topDownSizeBeforeSelection > 0f)
        {
            topDownOrthographicSize = topDownSizeBeforeSelection;
        }
        ApplyCameraMode();
    }

    /// <summary>
    /// Applies a free mouse-wheel zoom step while a top-down camera is active.
    /// Positive scroll zooms in, negative scroll zooms out.
    /// </summary>
    public void ZoomTopDown(float scrollDelta)
    {
        if (topDownCamera == null || Mathf.Abs(scrollDelta) < 0.01f)
        {
            return;
        }

        float factor = scrollDelta > 0f
            ? topDownZoomStep
            : 1f / topDownZoomStep;
        topDownOrthographicSize = Mathf.Clamp(
            topDownOrthographicSize * factor,
            topDownMinOrthographicSize,
            topDownMaxOrthographicSize);
        topDownCamera.orthographic = true;
        topDownCamera.orthographicSize = topDownOrthographicSize;
    }

    private void HandleTopDownZoom()
    {
        if (currentMode != CameraMode.TopDown || topDownCamera == null)
        {
            return;
        }

        if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
        {
            return;
        }

        if (Mouse.current != null)
        {
            ZoomTopDown(Mouse.current.scroll.ReadValue().y);
        }
    }

    private void ApplyCameraMode()
    {
        SetEnabled(thirdPersonCamera, currentMode == CameraMode.ThirdPerson);
        SetEnabled(firstPersonCamera, currentMode == CameraMode.FirstPerson);
        SetEnabled(topDownCamera, currentMode == CameraMode.TopDown);

        if (topDownCamera != null)
        {
            topDownCamera.orthographic = true;
            topDownCamera.orthographicSize = topDownOrthographicSize;
        }
    }

    private static void SetEnabled(Camera target, bool enabledState)
    {
        if (target != null)
        {
            target.enabled = enabledState;
        }
    }

    private static Camera FindCamera(string objectName)
    {
        GameObject cameraObject = GameObject.Find(objectName);
        return cameraObject != null ? cameraObject.GetComponent<Camera>() : null;
    }
}
