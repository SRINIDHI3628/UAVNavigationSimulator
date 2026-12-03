using UnityEngine;

public class DroneAudioManager : MonoBehaviour
{
    [Header("Audio")]
    [SerializeField, Range(0f, 1f)] private float masterVolume = 0.7f;
    [SerializeField] private float motorStartSpeed = 0.15f;

    private SimulationManager simulationManager;
    private PathFollower pathFollower;
    private CollisionManager collisionManager;
    private DroneController droneController;
    private AudioSource motorSource;
    private AudioSource effectsSource;
    private AudioClip motorClip;
    private AudioClip takeoffClip;
    private AudioClip landingClip;
    private AudioClip collisionClip;
    private AudioClip destinationClip;
    private bool wasFlying;
    private bool collisionSubscribed;

    public float MasterVolume => masterVolume;

    private void Awake()
    {
        simulationManager = FindFirstObjectByType<SimulationManager>();
        pathFollower = GetComponent<PathFollower>();
        collisionManager = GetComponent<CollisionManager>();
        droneController = GetComponent<DroneController>();

        motorSource = gameObject.AddComponent<AudioSource>();
        motorSource.loop = true;
        motorSource.playOnAwake = false;
        motorSource.spatialBlend = 0.8f;
        motorSource.rolloffMode = AudioRolloffMode.Linear;
        motorSource.minDistance = 4f;
        motorSource.maxDistance = 45f;

        effectsSource = gameObject.AddComponent<AudioSource>();
        effectsSource.playOnAwake = false;
        effectsSource.spatialBlend = 0.65f;

        motorClip = CreateTone("ProceduralMotor", 115f, 1f, 0.22f, true);
        takeoffClip = CreateTone("Takeoff", 360f, 0.35f, 0.3f, false);
        landingClip = CreateTone("Landing", 190f, 0.45f, 0.25f, false);
        collisionClip = CreateTone("CollisionWarning", 760f, 0.5f, 0.4f, false);
        destinationClip = CreateTone("DestinationReached", 900f, 0.7f, 0.3f, false);

        motorSource.clip = motorClip;
        SubscribeCollision();
    }

    private void Update()
    {
        if (pathFollower == null)
        {
            return;
        }

        bool isFlying = pathFollower.IsFlying;
        bool isPaused = pathFollower.IsPaused;

        if (isFlying && !wasFlying)
        {
            PlayEffect(takeoffClip);
        }

        if (isFlying && !isPaused)
        {
            if (!motorSource.isPlaying)
            {
                motorSource.Play();
            }

            float speed = droneController != null
                ? droneController.GetComponent<Rigidbody>().linearVelocity.magnitude
                : 1f;
            motorSource.volume = masterVolume * Mathf.Lerp(
                motorStartSpeed,
                1f,
                Mathf.Clamp01(speed / 8f));
            motorSource.pitch = Mathf.Lerp(0.85f, 1.15f, Mathf.Clamp01(speed / 8f));
        }
        else
        {
            if (motorSource.isPlaying)
            {
                motorSource.Stop();
            }
        }

        if (wasFlying && !isFlying && simulationManager != null)
        {
            float distanceToDestination = Vector3.Distance(
                transform.position,
                simulationManager.PathfindingManager.DestinationPosition);

            if (distanceToDestination < 2.5f)
            {
                PlayEffect(landingClip);
                PlayEffect(destinationClip);
            }
            else if (!simulationManager.CollisionActive)
            {
                PlayEffect(landingClip);
            }
        }

        wasFlying = isFlying;
    }

    public void SetMasterVolume(float volume)
    {
        masterVolume = Mathf.Clamp01(volume);
        motorSource.volume = masterVolume;
    }

    private void SubscribeCollision()
    {
        if (collisionManager != null && !collisionSubscribed)
        {
            collisionManager.CollisionDetected += HandleCollision;
            collisionSubscribed = true;
        }
    }

    private void HandleCollision(CollisionManager source)
    {
        PlayEffect(collisionClip);
    }

    private void PlayEffect(AudioClip clip)
    {
        if (clip != null && effectsSource != null)
        {
            effectsSource.PlayOneShot(clip, masterVolume);
        }
    }

    private AudioClip CreateTone(
        string clipName,
        float frequency,
        float duration,
        float amplitude,
        bool motor)
    {
        const int sampleRate = 44100;
        int sampleCount = Mathf.Max(1, Mathf.RoundToInt(sampleRate * duration));
        AudioClip clip = AudioClip.Create(clipName, sampleCount, 1, sampleRate, false);
        float[] samples = new float[sampleCount];

        for (int i = 0; i < samples.Length; i++)
        {
            float time = i / (float)sampleRate;
            float envelope = motor
                ? 1f
                : Mathf.Sin(Mathf.PI * i / samples.Length);
            float harmonic = motor
                ? Mathf.Sin(time * frequency * Mathf.PI * 2f) +
                  Mathf.Sin(time * frequency * 2.01f * Mathf.PI * 2f) * 0.35f
                : Mathf.Sin(time * frequency * Mathf.PI * 2f);
            samples[i] = harmonic * amplitude * envelope;
        }

        clip.SetData(samples, 0);
        return clip;
    }

    private void OnDisable()
    {
        if (collisionManager != null && collisionSubscribed)
        {
            collisionManager.CollisionDetected -= HandleCollision;
            collisionSubscribed = false;
        }

        if (motorSource != null)
        {
            motorSource.Stop();
        }
    }
}