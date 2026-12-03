using UnityEngine;
using UnityEngine.Rendering;

public class EnvironmentLightingController : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private Light sun;

    [Header("Day")]
    [SerializeField] private float dayIntensity = 1.25f;
    [SerializeField] private Color dayColor = new Color(1f, 0.95f, 0.86f);
    [SerializeField] private Color dayAmbient = new Color(0.38f, 0.42f, 0.5f);

    [Header("Night")]
    [SerializeField] private float nightIntensity = 0.24f;
    [SerializeField] private Color nightColor = new Color(0.28f, 0.38f, 0.65f);
    [SerializeField] private Color nightAmbient = new Color(0.06f, 0.08f, 0.16f);

    private bool nightMode;

    public bool NightMode => nightMode;

    private void Awake()
    {
        if (sun == null)
        {
            GameObject sunObject = GameObject.Find("Sun");
            if (sunObject != null)
            {
                sun = sunObject.GetComponent<Light>();
            }
        }

        ApplyLighting();
    }

    public void ToggleDayNight()
    {
        nightMode = !nightMode;
        ApplyLighting();
    }

    public void SetNightMode(bool enabled)
    {
        nightMode = enabled;
        ApplyLighting();
    }

    private void ApplyLighting()
    {
        if (sun != null)
        {
            sun.intensity = nightMode ? nightIntensity : dayIntensity;
            sun.color = nightMode ? nightColor : dayColor;
            sun.shadows = LightShadows.Soft;
        }

        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = nightMode ? nightAmbient : dayAmbient;
        RenderSettings.reflectionIntensity = nightMode ? 0.35f : 1f;
        RenderSettings.fog = false;
    }
}