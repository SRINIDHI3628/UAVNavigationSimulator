using UnityEngine;
using UnityEngine.UI;
using UnityEngine.InputSystem.UI;

public class SimulationUI : MonoBehaviour
{
    private SimulationManager sim;
    private Text status, algorithm, mode, flight, path, distance, explored, generated, waypoints, replans, avoidances, execution, duration, collisions, progress, speed;
    private Text sensorForward, sensorBackward, sensorLeft, sensorRight, sensorUp, sensorDown;
    private Text missionState, missionProgress, missionCurrent;
    private Text selectionMode, selectionStart, selectionDestination, selectionAlgorithm, selectionRoute;
    private readonly Color panel = new Color(0.035f, 0.055f, 0.08f, 0.94f);
    private readonly Color green = new Color(0.25f, 0.9f, 0.48f);
    private readonly Color blue = new Color(0.25f, 0.62f, 1f);
    private readonly Color yellow = new Color(1f, 0.78f, 0.2f);
    private readonly Color red = new Color(1f, 0.28f, 0.28f);
    private readonly Color white = new Color(0.88f, 0.92f, 0.97f);
    private readonly Color muted = new Color(0.55f, 0.63f, 0.72f);

    private void Awake()
    {
        sim = FindFirstObjectByType<SimulationManager>();
        Build();
    }

    private void Update()
    {
        if (sim != null) Refresh();
    }

    private void Build()
    {
        if (FindFirstObjectByType<Canvas>() != null) return;
        EnsureEventSystem();

        GameObject go = new GameObject("SimulatorCanvas");
        go.transform.SetParent(transform, false);
        Canvas canvas = go.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;
        CanvasScaler scaler = go.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        go.AddComponent<GraphicRaycaster>();

        Panel("Header", canvas.transform, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0, 76), Vector2.zero, panel);
        Text title = Label("UAV NAVIGATION SIMULATOR", canvas.transform, 24, white, TextAnchor.MiddleLeft);
        Rect(title.rectTransform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(520, 56), new Vector2(28, -4));
        status = Label("● READY", canvas.transform, 16, green, TextAnchor.MiddleRight);
        Rect(status.rectTransform, new Vector2(1, 1), new Vector2(1, 1), new Vector2(420, 52), new Vector2(-28, -6));

        Panel("LeftControlPanel", canvas.transform, Vector2.zero, new Vector2(0, 1), new Vector2(350, -96), new Vector2(18, -84), panel);
        Panel("RightStatsPanel", canvas.transform, new Vector2(1, 0), new Vector2(1, 1), new Vector2(320, -96), new Vector2(-18, -84), panel);

        BuildControls(canvas.transform.Find("LeftControlPanel"));
        BuildStats(canvas.transform.Find("RightStatsPanel"));
        BuildVisualizationControls(canvas.transform);
        BuildSensorPanel(canvas.transform);
        BuildMissionPanel(canvas.transform);
        BuildSelectionPanel(canvas.transform);
    }

    private void BuildControls(Transform parent)
    {
        float y = -22;
        Section("FLIGHT MODE", parent, ref y);
        Button("Manual", parent, ref y, green, sim.SetManualMode);
        Button("Autonomous", parent, ref y, blue, sim.SetAutonomousMode);
        Section("PATHFINDING ALGORITHM", parent, ref y);
        Button("A*", parent, ref y, yellow, sim.SelectAStar);
        Button("Dijkstra", parent, ref y, yellow, sim.SelectDijkstra);
        Section("FLIGHT CONTROLS", parent, ref y);
        Button("Plan Route", parent, ref y, blue, sim.PlanRoute);
        Button("Start", parent, ref y, green, sim.StartAutonomousFlight);
        Button("Pause", parent, ref y, yellow, sim.PauseAutonomousFlight);
        Button("Resume", parent, ref y, green, sim.ResumeAutonomousFlight);
        Button("Stop", parent, ref y, red, sim.StopAutonomousFlight);
        Button("Reset", parent, ref y, white, sim.ResetSimulation);
        Section("CAMERA", parent, ref y);
        Button("First Person", parent, ref y, blue, sim.SetFirstPersonCamera);
        Button("Third Person", parent, ref y, blue, sim.SetThirdPersonCamera);
        Button("Top Down", parent, ref y, blue, sim.SetTopDownCamera);
        Section("ENVIRONMENT", parent, ref y);
        Button("Add Obstacle", parent, ref y, red, sim.AddObstacleMode);
        Button("Remove Obstacle", parent, ref y, red, sim.RemoveObstacleMode);
        Button("Building Obstacle", parent, ref y, red, sim.SelectBuildingObstacle);
        Button("Tree Obstacle", parent, ref y, green, sim.SelectTreeObstacle);
        Button("Pole Obstacle", parent, ref y, yellow, sim.SelectPoleObstacle);
        Button("Temporary Structure", parent, ref y, blue, sim.SelectTemporaryObstacle);
        Button("Rotate Placement", parent, ref y, white, sim.RotateObstaclePlacement);
        Button("Sensor Visuals", parent, ref y, blue, sim.ToggleSensorVisualization);
        Button("Regenerate Grid", parent, ref y, yellow, sim.RegenerateGrid);
        Button("Day / Night", parent, ref y, blue, sim.ToggleDayNight);
        Label("SIMULATION SPEED", parent, 12, muted, TextAnchor.MiddleLeft).rectTransform.anchoredPosition = new Vector2(16, y - 12);
        Slider slider = SpeedSlider(parent, new Vector2(0, y - 44));
        slider.onValueChanged.AddListener(sim.SetSimulationSpeed);
        speed = Label("1.0x", parent, 13, white, TextAnchor.MiddleRight);
        Rect(speed.rectTransform, new Vector2(1, 1), new Vector2(1, 1), new Vector2(52, 22), new Vector2(-16, y - 44));
    }

    private void BuildStats(Transform parent)
    {
        float y = -22;
        Section("LIVE STATISTICS", parent, ref y);
        algorithm = Stat(parent, "ALGORITHM", ref y);
        mode = Stat(parent, "FLIGHT MODE", ref y);
        flight = Stat(parent, "STATUS", ref y);
        path = Stat(parent, "PATH LENGTH", ref y);
        distance = Stat(parent, "DISTANCE TRAVELLED", ref y);
        explored = Stat(parent, "EXPLORED NODES", ref y);
        generated = Stat(parent, "GENERATED NODES", ref y);
        waypoints = Stat(parent, "WAYPOINTS", ref y);
        replans = Stat(parent, "REPLANS", ref y);
        avoidances = Stat(parent, "LOCAL AVOIDANCES", ref y);
        execution = Stat(parent, "EXECUTION TIME", ref y);
        duration = Stat(parent, "FLIGHT DURATION", ref y);
        collisions = Stat(parent, "COLLISIONS", ref y);
        progress = Stat(parent, "ROUTE PROGRESS", ref y);
    }

    private void BuildVisualizationControls(Transform parent)
    {
        Panel("VisualizationPanel", parent, new Vector2(0.5f, 0), new Vector2(0.5f, 0),
            new Vector2(850, 92), new Vector2(0, 54), panel);
        Transform panelTransform = parent.Find("VisualizationPanel");
        Text title = Label("PATH VISUALIZATION", panelTransform, 11, muted, TextAnchor.MiddleLeft);
        Rect(title.rectTransform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(150, 22), new Vector2(12, -16));

        string[] names = { "Grid", "Explored", "Route", "Waypoints", "Animate", "Play", "Pause", "Resume", "Skip", "Clear", "A* View", "Dijkstra View" };
        UnityEngine.Events.UnityAction[] actions =
        {
            sim.ToggleGridVisualization, sim.ToggleExploredVisualization, sim.ToggleRouteVisualization,
            sim.ToggleWaypointVisualization, sim.ToggleSearchAnimation, sim.PlaySearchVisualization,
            sim.PauseSearchVisualization, sim.ResumeSearchVisualization, sim.SkipSearchVisualization, sim.ClearVisualization,
            sim.CompareAStarVisualization, sim.CompareDijkstraVisualization
        };
        Color[] colors = { blue, blue, yellow, white, green, green, yellow, green, yellow, red, yellow, blue };
        for (int i = 0; i < names.Length; i++)
        {
            CompactButton(names[i], panelTransform, actions[i], colors[i], new Vector2(-360 + i * 66, -45), 62);
        }

        Slider speedSlider = SpeedSlider(panelTransform, new Vector2(290, -16));
        speedSlider.minValue = 10f;
        speedSlider.maxValue = 600f;
        speedSlider.value = 180f;
        speedSlider.onValueChanged.AddListener(sim.SetSearchAnimationSpeed);
    }

    private void BuildSensorPanel(Transform parent)
    {
        Panel("SensorPanel", parent, new Vector2(0.5f, 1), new Vector2(0.5f, 1),
            new Vector2(300, 158), new Vector2(0, -90), panel);
        Transform sensorPanel = parent.Find("SensorPanel");
        Text title = Label("PROXIMITY SENSORS", sensorPanel, 12, muted, TextAnchor.MiddleLeft);
        Rect(title.rectTransform, new Vector2(0, 1), new Vector2(1, 1),
            new Vector2(-24, 24), new Vector2(12, -14));

        sensorForward = SensorLabel("FWD", sensorPanel, new Vector2(12, -45));
        sensorBackward = SensorLabel("BACK", sensorPanel, new Vector2(154, -45));
        sensorLeft = SensorLabel("LEFT", sensorPanel, new Vector2(12, -82));
        sensorRight = SensorLabel("RIGHT", sensorPanel, new Vector2(154, -82));
        sensorUp = SensorLabel("UP", sensorPanel, new Vector2(12, -119));
        sensorDown = SensorLabel("DOWN", sensorPanel, new Vector2(154, -119));
    }

    private void BuildMissionPanel(Transform parent)
    {
        Panel("MissionPanel", parent, new Vector2(0.5f, 0), new Vector2(0.5f, 0),
            new Vector2(820, 118), new Vector2(0, 178), panel);
        Transform missionPanel = parent.Find("MissionPanel");
        Text title = Label("AUTONOMOUS MISSION", missionPanel, 11, muted, TextAnchor.MiddleLeft);
        Rect(title.rectTransform, new Vector2(0, 1), new Vector2(0, 1),
            new Vector2(180, 20), new Vector2(10, -14));

        missionState = Label("IDLE", missionPanel, 11, green, TextAnchor.MiddleLeft);
        Rect(missionState.rectTransform, new Vector2(0, 1), new Vector2(0, 1),
            new Vector2(180, 22), new Vector2(205, -14));
        missionProgress = Label("0 / 0 WAYPOINTS", missionPanel, 11, white, TextAnchor.MiddleLeft);
        Rect(missionProgress.rectTransform, new Vector2(0, 1), new Vector2(0, 1),
            new Vector2(150, 22), new Vector2(390, -14));
        missionCurrent = Label("CURRENT: --", missionPanel, 10, muted, TextAnchor.MiddleLeft);
        Rect(missionCurrent.rectTransform, new Vector2(0, 1), new Vector2(0, 1),
            new Vector2(600, 20), new Vector2(10, -38));

        string[] names = { "Add WP", "Add Dest", "Prev", "Next", "Remove Sel", "Clear", "Start", "Pause", "Resume", "Abort", "Mission Vis" };
        UnityEngine.Events.UnityAction[] actions =
        {
            sim.AddMissionWaypointAtDrone, sim.AddMissionWaypointAtDestination,
            sim.SelectPreviousMissionWaypoint, sim.SelectNextMissionWaypoint,
            sim.RemoveSelectedMissionWaypoint, sim.ClearMission, sim.StartMission,
            sim.PauseMission, sim.ResumeMission, sim.AbortMission,
            sim.ToggleMissionVisualization
        };
        Color[] colors = { blue, blue, white, white, red, red, green, yellow, green, red, white };
        for (int i = 0; i < names.Length; i++)
        {
            CompactButton(names[i], missionPanel, actions[i], colors[i],
                new Vector2(-270 + i * 67, -91), 63);
        }
    }

    private void BuildSelectionPanel(Transform parent)
    {
        Panel("PointSelectionPanel", parent, new Vector2(0.5f, 0), new Vector2(0.5f, 0),
            new Vector2(820, 112), new Vector2(0, 306), panel);
        Transform selectionPanel = parent.Find("PointSelectionPanel");

        Text title = Label("INTERACTIVE AUTONOMOUS ROUTE", selectionPanel, 11, muted, TextAnchor.MiddleLeft);
        Rect(title.rectTransform, new Vector2(0, 1), new Vector2(0, 1),
            new Vector2(220, 20), new Vector2(10, -14));

        selectionMode = Label("SELECT START", selectionPanel, 11, green, TextAnchor.MiddleLeft);
        Rect(selectionMode.rectTransform, new Vector2(0, 1), new Vector2(0, 1),
            new Vector2(170, 20), new Vector2(240, -14));
        selectionAlgorithm = Label("ALGORITHM: A*", selectionPanel, 11, yellow, TextAnchor.MiddleLeft);
        Rect(selectionAlgorithm.rectTransform, new Vector2(0, 1), new Vector2(0, 1),
            new Vector2(160, 20), new Vector2(430, -14));

        selectionStart = Label("START: --", selectionPanel, 10, green, TextAnchor.MiddleLeft);
        Rect(selectionStart.rectTransform, new Vector2(0, 1), new Vector2(0, 1),
            new Vector2(190, 20), new Vector2(10, -38));
        selectionDestination = Label("DESTINATION: --", selectionPanel, 10, red, TextAnchor.MiddleLeft);
        Rect(selectionDestination.rectTransform, new Vector2(0, 1), new Vector2(0, 1),
            new Vector2(210, 20), new Vector2(205, -38));
        selectionRoute = Label("Select both points.", selectionPanel, 10, white, TextAnchor.MiddleLeft);
        Rect(selectionRoute.rectTransform, new Vector2(0, 1), new Vector2(0, 1),
            new Vector2(380, 20), new Vector2(420, -38));

        CompactButton("Select Start", selectionPanel, sim.SelectStartPointMode,
            green, new Vector2(-292, -84), 106);
        CompactButton("Select Dest", selectionPanel, sim.SelectDestinationPointMode,
            red, new Vector2(-178, -84), 106);
        CompactButton("Generate Path", selectionPanel, sim.GenerateSelectedPath,
            blue, new Vector2(-58, -84), 112);
        CompactButton("Start Flight", selectionPanel, sim.StartSelectedAutonomousFlight,
            green, new Vector2(62, -84), 104);
        CompactButton("Clear Points", selectionPanel, sim.ClearPointSelection,
            red, new Vector2(176, -84), 104);
        CompactButton("Return Camera", selectionPanel, sim.ReturnToPreviousCamera,
            white, new Vector2(292, -84), 112);
    }

    private Text SensorLabel(string name, Transform parent, Vector2 position)
    {
        Text label = Label(name + "\n--", parent, 11, white, TextAnchor.MiddleLeft);
        Rect(label.rectTransform, new Vector2(0, 1), new Vector2(0, 1),
            new Vector2(130, 30), position);
        return label;
    }

    private void CompactButton(string name, Transform parent, UnityEngine.Events.UnityAction action, Color color, Vector2 position, float width)
    {
        GameObject go = new GameObject(name + "VisualizationButton");
        go.transform.SetParent(parent, false);
        Image image = go.AddComponent<Image>();
        image.color = new Color(color.r * .28f, color.g * .28f, color.b * .28f, .95f);
        Button button = go.AddComponent<Button>();
        button.targetGraphic = image;
        button.onClick.AddListener(action);
        Text text = Label(name, go.transform, 10, white, TextAnchor.MiddleCenter);
        text.rectTransform.anchorMin = Vector2.zero;
        text.rectTransform.anchorMax = Vector2.one;
        text.rectTransform.offsetMin = Vector2.zero;
        text.rectTransform.offsetMax = Vector2.zero;
        Rect(go.GetComponent<RectTransform>(), new Vector2(.5f, 1), new Vector2(.5f, 1),
            new Vector2(width, 25), position);
    }

    private Text Stat(Transform parent, string name, ref float y)
    {
        Text t = Label(name + "\n--", parent, 14, white, TextAnchor.MiddleLeft);
        Rect(t.rectTransform, new Vector2(0, 1), new Vector2(1, 1), new Vector2(-28, 46), new Vector2(0, y - 4));
        y -= 56;
        return t;
    }

    private void Section(string name, Transform parent, ref float y)
    {
        Text t = Label(name, parent, 12, muted, TextAnchor.MiddleLeft);
        Rect(t.rectTransform, new Vector2(0, 1), new Vector2(1, 1), new Vector2(-28, 22), new Vector2(0, y));
        y -= 28;
    }

    private void Button(string name, Transform parent, ref float y, Color color, UnityEngine.Events.UnityAction action)
    {
        GameObject go = new GameObject(name + "Button");
        go.transform.SetParent(parent, false);
        Image image = go.AddComponent<Image>();
        image.color = new Color(color.r * .28f, color.g * .28f, color.b * .28f, .95f);
        Button button = go.AddComponent<Button>();
        button.targetGraphic = image;
        button.onClick.AddListener(action);
        Text text = Label(name, go.transform, 13, white, TextAnchor.MiddleLeft);
        text.rectTransform.anchorMin = Vector2.zero;
        text.rectTransform.anchorMax = Vector2.one;
        text.rectTransform.offsetMin = new Vector2(14, 0);
        text.rectTransform.offsetMax = new Vector2(-10, 0);
        Rect(go.GetComponent<RectTransform>(), new Vector2(0, 1), new Vector2(1, 1), new Vector2(-28, 30), new Vector2(0, y - 15));
        y -= 36;
    }

    private Slider SpeedSlider(Transform parent, Vector2 pos)
    {
        GameObject go = new GameObject("SimulationSpeedSlider");
        go.transform.SetParent(parent, false);
        Slider slider = go.AddComponent<Slider>();
        slider.minValue = .5f;
        slider.maxValue = 3f;
        slider.value = 1f;
        Rect(go.GetComponent<RectTransform>(), new Vector2(0, 1), new Vector2(1, 1), new Vector2(-80, 24), pos);
        GameObject bg = new GameObject("Background");
        bg.transform.SetParent(go.transform, false);
        Image bgImage = bg.AddComponent<Image>();
        bgImage.color = new Color(.15f, .2f, .27f, 1);
        Rect(bg.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        GameObject fill = new GameObject("Fill");
        fill.transform.SetParent(go.transform, false);
        Image fillImage = fill.AddComponent<Image>();
        fillImage.color = yellow;
        Rect(fill.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        GameObject handle = new GameObject("Handle");
        handle.transform.SetParent(go.transform, false);
        Image handleImage = handle.AddComponent<Image>();
        handleImage.color = white;
        Rect(handle.GetComponent<RectTransform>(), Vector2.zero, Vector2.zero, new Vector2(18, 18), Vector2.zero);
        slider.targetGraphic = handleImage;
        slider.fillRect = fill.GetComponent<RectTransform>();
        slider.handleRect = handle.GetComponent<RectTransform>();
        return slider;
    }

    private Text Label(string content, Transform parent, int size, Color color, TextAnchor align)
    {
        GameObject go = new GameObject("Text_" + content.Replace(" ", string.Empty));
        go.transform.SetParent(parent, false);
        Text text = go.AddComponent<Text>();
        text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        text.text = content;
        text.fontSize = size;
        text.color = color;
        text.alignment = align;
        text.raycastTarget = false;
        return text;
    }

    private void Panel(string name, Transform parent, Vector2 min, Vector2 max, Vector2 size, Vector2 pos, Color color)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        Image image = go.AddComponent<Image>();
        image.color = color;
        Rect(go.GetComponent<RectTransform>(), min, max, size, pos);
    }

    private static void Rect(RectTransform r, Vector2 min, Vector2 max, Vector2 size, Vector2 pos)
    {
        r.anchorMin = min;
        r.anchorMax = max;
        r.pivot = new Vector2(max.x == 1 ? 1 : 0, max.y == 1 ? 1 : 0);
        r.sizeDelta = size;
        r.anchoredPosition = pos;
    }

    private void Refresh()
    {
        algorithm.text = "ALGORITHM\n" + sim.SelectedAlgorithmName;
        mode.text = "FLIGHT MODE\n" + sim.FlightMode.ToString().ToUpperInvariant();
        flight.text = "STATUS\n" + sim.FlightStatus;
        path.text = "PATH LENGTH\n" + sim.PathLength.ToString("F1") + " m";
        distance.text = "DISTANCE TRAVELLED\n" + sim.DistanceTravelled.ToString("F1") + " m";
        explored.text = "EXPLORED NODES\n" + sim.ExploredNodes;
        generated.text = "GENERATED NODES\n" + sim.GeneratedNodes;
        waypoints.text = "WAYPOINTS\n" + sim.WaypointCount;
        replans.text = "REPLANS\n" + sim.ReplanCount;
        avoidances.text = "LOCAL AVOIDANCES\n" + sim.SuccessfulLocalAvoidances;
        execution.text = "EXECUTION TIME\n" + sim.PathfindingMilliseconds.ToString("F3") + " ms";
        duration.text = "FLIGHT DURATION\n" + sim.FlightDuration.ToString("F1") + " s";
        collisions.text = "COLLISIONS\n" + sim.CollisionCount;
        progress.text = "ROUTE PROGRESS\n" + sim.RouteCompletionPercent.ToString("F0") + "%  |  " + sim.RemainingRouteDistance.ToString("F1") + " m";
        speed.text = sim.SimulationSpeed.ToString("F1") + "x";
        status.text = "● " + sim.FlightStatus;
        status.color = sim.CollisionActive ? red : green;
        algorithm.color = sim.SelectedAlgorithmName == "A*" ? yellow : blue;
        mode.color = sim.FlightMode == SimulationFlightMode.Autonomous ? blue : green;
        flight.color = sim.CollisionActive ? red : white;
        RefreshSelection();
        RefreshSensors();
        RefreshMission();
    }

    private void RefreshSelection()
    {
        if (selectionMode == null)
        {
            return;
        }

        selectionMode.text = sim.SelectionModeLabel +
                             (sim.PointSelectionEnabled ? " ACTIVE" : " READY");
        selectionMode.color = sim.PointSelectionMode == AutonomousPointSelectionMode.Start
            ? green
            : red;
        selectionAlgorithm.text = "ALGORITHM: " + sim.SelectedAlgorithmName;
        selectionAlgorithm.color = sim.SelectedAlgorithmName == "A*" ? yellow : blue;
        selectionStart.text = sim.HasSelectedStart
            ? "START: " + FormatPoint(sim.SelectedStartPosition)
            : "START: --";
        selectionDestination.text = sim.HasSelectedDestination
            ? "DESTINATION: " + FormatPoint(sim.SelectedDestinationPosition)
            : "DESTINATION: --";
        selectionRoute.text = sim.SelectionStatus;
        selectionRoute.color = sim.SelectionStatus.Contains("valid") ||
                               sim.SelectionStatus.Contains("Flying")
            ? green
            : white;
    }

    private static string FormatPoint(Vector3 point)
    {
        return "(" + point.x.ToString("F0") + ", " +
               point.z.ToString("F0") + ")";
    }

    private void RefreshMission()
    {
        MissionManager mission = sim.Mission;
        if (mission == null)
        {
            return;
        }

        missionState.text = mission.DisplayStatus;
        missionState.color = mission.State == MissionState.Failed ||
                             mission.State == MissionState.Aborted
            ? red
            : mission.State == MissionState.Completed
                ? green
                : blue;
        missionProgress.text = mission.CompletedWaypointCount + " / " +
                               mission.TotalWaypointCount + " WAYPOINTS";
        MissionWaypoint current = mission.CurrentWaypoint;
        missionCurrent.text = current == null
            ? "CURRENT: --"
            : "CURRENT: " + current.id + "  | SELECTED: " +
              mission.SelectedWaypointIndex + "  |  " +
              mission.CurrentWaypointDistance.ToString("F1") + " m  |  " +
              mission.HoverRemaining.ToString("F1") + " s";
    }

    private void RefreshSensors()
    {
        DroneSensorSystem sensors = sim.SensorSystem;
        if (sensors == null)
        {
            return;
        }

        RefreshSensorLabel(sensorForward, "FWD", sensors.Forward);
        RefreshSensorLabel(sensorBackward, "BACK", sensors.Backward);
        RefreshSensorLabel(sensorLeft, "LEFT", sensors.Left);
        RefreshSensorLabel(sensorRight, "RIGHT", sensors.Right);
        RefreshSensorLabel(sensorUp, "UP", sensors.Upward);
        RefreshSensorLabel(sensorDown, "DOWN", sensors.Downward);
    }

    private void RefreshSensorLabel(Text label, string name, DroneSensorReading reading)
    {
        if (label == null || reading == null)
        {
            return;
        }

        label.text = name + "\n" +
                     (reading.isDetected
                         ? "● " + reading.distance.ToString("F1") + " m"
                         : "○ CLEAR");
        label.color = reading.isDetected ? red : green;
    }

    private static void EnsureEventSystem()
    {
        if (FindFirstObjectByType<UnityEngine.EventSystems.EventSystem>() != null) return;
        GameObject go = new GameObject("SimulatorEventSystem");
        go.AddComponent<UnityEngine.EventSystems.EventSystem>();
        go.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
    }
}
