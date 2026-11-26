using System;
using UnityEngine;

/// <summary>
/// 模拟时间 + 数据库驱动：
/// - 24 小时循环，默认 08:00 开始，1 现实秒 = 10 模拟分钟；
/// - 按当前时间读取 15 分钟时段，并把三个参数发给对应面板；
/// - 用户刚拖过滑块时，该参数在 8 秒内保持手动值。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(1000)]
public sealed class MachineTimeController : MonoBehaviour
{
    [Header("模拟时钟")]
    [Range(0f, 24f)] public float startHour = 8f;
    [Min(0.1f)] public float minutesPerRealSecond = 10f;
    public bool loop = true;
    public bool interpolateBetweenSlots = true;
    public bool showClock = true;

    MachineTimeSlot[] _slots;
    string _sourcePath;
    float _minutes;
    int _currentSlot = -1;
    string _currentState = "";
    bool _paused;
    bool _loaded;

    PlatformController _platform;
    SpindleReciprocate _spindle;
    DrillController _drill;
    FiveAxisPose _pose;
    CuttingParameters _cutting;

    GUIStyle _panelStyle;
    GUIStyle _titleStyle;
    GUIStyle _timeStyle;
    GUIStyle _labelStyle;
    GUIStyle _smallStyle;
    GUIStyle _buttonStyle;
    GUIStyle _manualStyle;
    Texture2D _panelTexture;

    static Font _cjkFont;
    static bool _fontTried;

    public float CurrentMinutes => _minutes;
    public int CurrentSlot => _currentSlot;
    public bool IsPaused => _paused;

    /// <summary>当前时段的状态键：idle / warmup / running / paused / maintenance。</summary>
    public string CurrentStateKey => _currentState;

    /// <summary>当前时段的中文状态名。</summary>
    public string CurrentStateChinese => StateChinese(_currentState);

    public string CurrentStateEnglish => _currentState switch
    {
        "warmup" => "Warmup",
        "running" => "Running",
        "paused" => "Paused",
        "maintenance" => "Maintenance",
        _ => "Idle"
    };

    /// <summary>是否处于真正在切削的状态。</summary>
    public bool IsMachining => _currentState == "running";

    /// <summary>当前时段的完整数据（可能为 null）。</summary>
    public MachineTimeSlot CurrentSlotData =>
        (_slots != null && _currentSlot >= 0 && _currentSlot < _slots.Length) ? _slots[_currentSlot] : null;

    void Awake()
    {
        _minutes = Mathf.Repeat(startHour, 24f) * 60f;
        _slots = MachineTimeData.Load(out _sourcePath);
        _loaded = _slots != null && _slots.Length == MachineTimeData.SlotsPerDay;

        if (!_loaded)
            Debug.LogError("[MachineTime] 数据未就绪，时钟仍会运行，但不会驱动参数。");
    }

    void Start()
    {
        ResolveComponents();
        ApplyCurrentSlot();

        Debug.Log($"[MachineTime] start={FormatTime(_minutes)} speed={minutesPerRealSecond:0.#}x " +
                  $"slots={(_slots != null ? _slots.Length : 0)} source={_sourcePath}");
    }

    void Update()
    {
        ResolveComponents();

        if (!_paused)
        {
            _minutes += Time.deltaTime * minutesPerRealSecond;
            if (loop)
                _minutes = Mathf.Repeat(_minutes, 24f * 60f);
            else
                _minutes = Mathf.Clamp(_minutes, 0f, 24f * 60f - 0.001f);
        }

        ApplyCurrentSlot();
    }

    void ResolveComponents()
    {
        if (_platform == null)
            _platform = UnityEngine.Object.FindAnyObjectByType<PlatformController>();
        if (_spindle == null)
            _spindle = UnityEngine.Object.FindAnyObjectByType<SpindleReciprocate>();
        if (_drill == null)
            _drill = UnityEngine.Object.FindAnyObjectByType<DrillController>();
        if (_pose == null)
            _pose = UnityEngine.Object.FindAnyObjectByType<FiveAxisPose>();
        if (_cutting == null)
            _cutting = UnityEngine.Object.FindAnyObjectByType<CuttingParameters>();
    }

    void ApplyCurrentSlot()
    {
        if (!_loaded || _slots == null || _slots.Length < MachineTimeData.SlotsPerDay)
            return;

        float minutes = Mathf.Clamp(_minutes, 0f, 24f * 60f - 0.001f);
        int slot = Mathf.Clamp(
            Mathf.FloorToInt(minutes / MachineTimeData.SlotMinutes),
            0, MachineTimeData.SlotsPerDay - 1);
        int next = (slot + 1) % MachineTimeData.SlotsPerDay;

        float t = interpolateBetweenSlots
            ? (minutes - slot * MachineTimeData.SlotMinutes) / MachineTimeData.SlotMinutes
            : 0f;

        MachineTimeSlot a = _slots[slot];
        MachineTimeSlot b = _slots[next];

        float worktable = Mathf.Lerp(a.worktableSpeedMms, b.worktableSpeedMms, t);
        float spindle = Mathf.Lerp(a.spindleReciprocatingSpeedMms, b.spindleReciprocatingSpeedMms, t);
        float drill = Mathf.Lerp(a.drillRpm, b.drillRpm, t);
        float aAxis = Mathf.Lerp(a.aAxisDeg, b.aAxisDeg, t);
        float cAxis = Mathf.Lerp(a.cAxisDeg, b.cAxisDeg, t);
        float spindleSpeed = Mathf.Lerp(a.spindleSpeedRpm, b.spindleSpeedRpm, t);
        float feedRate = Mathf.Lerp(a.feedRateMmpm, b.feedRateMmpm, t);
        float cutDepth = Mathf.Lerp(a.cutDepthMm, b.cutDepthMm, t);
        float cutWidth = Mathf.Lerp(a.cutWidthMm, b.cutWidthMm, t);
        int tool = t < 0.5f ? a.toolNumber : b.toolNumber;

        if (_platform != null && !_platform.IsSpeedManual)
            _platform.SetExternalSpeedMms(worktable);
        if (_spindle != null && !_spindle.IsSpeedManual)
            _spindle.SetExternalSpeedMms(spindle);
        if (_drill != null && !_drill.IsRpmManual && _cutting == null)
            _drill.SetExternalRpm(drill);
        if (_pose != null)
            _pose.SetExternalPose(aAxis, cAxis);
        if (_cutting != null)
            _cutting.SetExternal(spindleSpeed, feedRate, cutDepth, cutWidth, tool);

        _currentSlot = slot;
        _currentState = a.machineState;

        if (_cutting != null)
            _cutting.machineStateKey = _currentState;
    }

    bool AnyManual =>
        (_platform != null && _platform.IsSpeedManual) ||
        (_spindle != null && _spindle.IsSpeedManual) ||
        (_drill != null && _drill.IsRpmManual) ||
        (_pose != null && _pose.IsManual) ||
        (_cutting != null && _cutting.IsManual);

    string FormatTime(float minutes)
    {
        int total = Mathf.FloorToInt(Mathf.Repeat(minutes, 24f * 60f));
        return $"{total / 60:00}:{total % 60:00}";
    }

    string StateChinese(string state)
    {
        switch (state)
        {
            case "warmup": return "Warmup";
            case "running": return "Running";
            case "paused": return "Paused";
            case "maintenance": return "Maintenance";
            default: return "Idle";
        }
    }

    void OnGUI()
    {
        if (!showClock)
            return;

        EnsureStyles();

        const float width = 430f;
        const float height = 320f;
        var panel = new Rect(16f, Screen.height - height - 16f, width, height);
        {
            Color boxColor = GUI.color;
            GUI.color = new Color(0.04f, 0.05f, 0.07f, 0.86f);
            GUI.DrawTexture(panel, Texture2D.whiteTexture);
            GUI.color = boxColor;
        }

        float left = panel.x + 16f;
        float top = panel.y + 10f;
        float contentWidth = panel.width - 32f;

        GUI.Label(new Rect(left, top, contentWidth, 18f), "Simulated time / DB driven", _titleStyle);

        string timeText = FormatTime(_minutes);
        GUI.Label(new Rect(left, top + 20f, 120f, 40f), timeText, _timeStyle);

        string slotText = _currentSlot >= 0 && _slots != null && _slots.Length > _currentSlot
            ? _slots[_currentSlot].timeSlot
            : "--:--";
        GUI.Label(new Rect(left + 132f, top + 24f, contentWidth - 132f, 18f),
            $"DB slot {slotText}", _smallStyle);
        GUI.Label(new Rect(left + 132f, top + 42f, contentWidth - 132f, 18f),
            CurrentStateEnglish, _smallStyle);

        GUI.Label(new Rect(left, top + 62f, 120f, 18f),
            $"Time scale x{minutesPerRealSecond:0.#}", _smallStyle);

        if (AnyManual)
            GUI.Label(new Rect(left + 130f, top + 62f, contentWidth - 130f, 18f),
                "Manual override", _manualStyle);
        else
            GUI.Label(new Rect(left + 130f, top + 62f, contentWidth - 130f, 18f),
                "Following DB", _smallStyle);

        float buttonY = top + 92f;
        if (GUI.Button(new Rect(left, buttonY, 62f, 24f), _paused ? "Resume" : "Pause", _buttonStyle))
            _paused = !_paused;

        if (GUI.Button(new Rect(left + 70f, buttonY, 52f, 24f), "×1", _buttonStyle))
            minutesPerRealSecond = 1f;
        if (GUI.Button(new Rect(left + 128f, buttonY, 52f, 24f), "×10", _buttonStyle))
            minutesPerRealSecond = 10f;
        if (GUI.Button(new Rect(left + 186f, buttonY, 52f, 24f), "×60", _buttonStyle))
            minutesPerRealSecond = 60f;

        // ---------------- 五轴姿态 ----------------
        float poseY = top + 126f;
        GUI.Label(new Rect(left, poseY, contentWidth, 18f), "5-axis pose / A and C rotary", _titleStyle);
        poseY += 22f;

        if (_pose != null && _pose.IsReady)
        {
            float aNow = _pose.TargetADeg;
            float cNow = _pose.TargetCDeg;

            poseY = DrawPoseAxis(left, poseY, contentWidth, "A axis", aNow, _pose.aRange, true);
            poseY = DrawPoseAxis(left, poseY, contentWidth, "C axis", cNow, _pose.cRange, false);

            _pose.ReadPose(out _, out Vector3 tcpTableMm, out Vector3 toolVector);

            GUI.Label(new Rect(left, poseY, contentWidth, 16f),
                $"Tool tip · table coords  X {tcpTableMm.x:+0.0;-0.0;0}  Y {tcpTableMm.y:+0.0;-0.0;0}  Z {tcpTableMm.z:+0.0;-0.0;0} mm",
                _smallStyle);
            poseY += 18f;

            GUI.Label(new Rect(left, poseY, contentWidth, 16f),
                $"Tool vector  i {toolVector.x:+0.00;-0.00;0.00}  j {toolVector.y:+0.00;-0.00;0.00}  k {toolVector.z:+0.00;-0.00;0.00}",
                _smallStyle);

            if (_pose.CTableOwnedByOther)
                GUI.Label(new Rect(left, poseY + 16f, contentWidth, 16f), "Pallet demo running · C axis taken over", _manualStyle);
        }
        else
        {
            GUI.Label(new Rect(left, poseY, contentWidth, 16f), "FiveAxisPose not found", _manualStyle);
        }

        GUI.Label(new Rect(left, panel.yMax - 20f, contentWidth, 16f),
            "96 slots x 15 min · 23:45 -> 00:00 loop", _smallStyle);
    }

    /// <summary>拖动 A/C 滑块写入手动姿态，8 秒内优先于数据库。</summary>
    float DrawPoseAxis(float left, float y, float width, string label, float value, Vector2 range, bool isA)
    {
        GUI.Label(new Rect(left, y, width, 16f), $"{label}   {value:+0.0;-0.0;0}°", _labelStyle);
        float next = GUI.HorizontalSlider(new Rect(left, y + 16f, width, 12f), value, range.x, range.y);

        if (Mathf.Abs(next - value) > 1e-4f)
        {
            float a = isA ? next : _pose.TargetADeg;
            float c = isA ? _pose.TargetCDeg : next;
            _pose.SetManualPose(a, c);
        }

        return y + 34f;
    }

    void EnsureStyles()
    {
        if (_panelStyle != null)
            return;

        _panelTexture = new Texture2D(1, 1, TextureFormat.RGBA32, false);
        _panelTexture.SetPixel(0, 0, new Color(0.04f, 0.05f, 0.07f, 0.82f));
        _panelTexture.Apply();

        Font font = GetCjkFont();

        _panelStyle = new GUIStyle
        {
            normal = { background = _panelTexture },
            border = new RectOffset(0, 0, 0, 0),
            padding = new RectOffset(0, 0, 0, 0),
        };

        _titleStyle = new GUIStyle
        {
            fontSize = 14,
            fontStyle = FontStyle.Bold,
            normal = { textColor = Color.white },
        };
        _timeStyle = new GUIStyle
        {
            fontSize = 30,
            fontStyle = FontStyle.Bold,
            normal = { textColor = Color.white },
        };
        _labelStyle = new GUIStyle
        {
            fontSize = 12,
            normal = { textColor = Color.white },
        };
        _smallStyle = new GUIStyle
        {
            fontSize = 11,
            normal = { textColor = Color.white },
        };
        _manualStyle = new GUIStyle
        {
            fontSize = 11,
            fontStyle = FontStyle.Bold,
            normal = { textColor = Color.white },
        };
        _buttonStyle = new GUIStyle(GUI.skin.button) { fontSize = 11 };
        _buttonStyle.normal.textColor = Color.white;
        _buttonStyle.hover.textColor = Color.white;
        _buttonStyle.active.textColor = Color.white;

        if (font != null)
        {
            _titleStyle.font = font;
            _timeStyle.font = font;
            _labelStyle.font = font;
            _smallStyle.font = font;
            _manualStyle.font = font;
            _buttonStyle.font = font;
        }
    }

    static Font GetCjkFont()
    {
        return CjkFont.Get();
    }

    void OnDestroy()
    {
        if (_panelTexture != null)
            Destroy(_panelTexture);
    }
}

/// <summary>场景里没有 MachineTimeSystem 时的运行时兜底。</summary>
public static class MachineTimeBootstrap
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void EnsureTimeSystem()
    {
        if (UnityEngine.Object.FindAnyObjectByType<MachineTimeController>() != null)
            return;

        var go = new GameObject("MachineTimeSystem");
        go.AddComponent<MachineTimeController>();
    }
}
