using System.Runtime.InteropServices;
using UnityEngine;

/// <summary>
/// 每 2 秒把三台机器的参数各上报一次（共 3 条），
/// 每台机器使用自己的状态：正在查看的那台读实时值，其余读会话里保存的值。
/// </summary>
public sealed class MachineReporter : MonoBehaviour
{
    [Tooltip("上报间隔（秒）。")]
    public float interval = 5f;

    [Tooltip("把当前机器实时值同步进会话状态的间隔（秒）。")]
    public float captureInterval = 0.4f;

    const int Count = 3;
    const int Fields = 21;

    readonly float[][] _snap = new float[Count][];
    readonly bool[] _visited = new bool[Count];
    float _timer;
    float _captureTimer;

    DrillController _drill;
    SpindleReciprocate _spindle;
    PlatformController _platform;
    FiveAxisPose _pose;
    CuttingParameters[] _cuttingAll = new CuttingParameters[0];
    MachineOee[] _oeeAll = new MachineOee[0];
    MachineHealth[] _healthAll = new MachineHealth[0];
    MachineTimeController _time;

#if UNITY_WEBGL && !UNITY_EDITOR
    [DllImport("__Internal")]
    static extern void MachineBridge_Push(
        int machine, float rpm, float spindle, float px, float py, float pz,
        float sRpm, float feed, float ap, float ae, int tool,
        float aDeg, float cDeg,
        float oee, float availability, float performance, float quality,
        float temp, float vibration, float spindleLoad, float toolLife);
#endif

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (FindAnyObjectByType<MachineReporter>() != null)
            return;

        var go = new GameObject("MachineReporter");
        go.AddComponent<MachineReporter>();
    }

    void Awake()
    {
        for (int i = 0; i < Count; i++)
            _snap[i] = new float[Fields];

        _drill = FindAnyObjectByType<DrillController>();
        _spindle = FindAnyObjectByType<SpindleReciprocate>();
        _platform = FindAnyObjectByType<PlatformController>();
    }

    void Update()
    {
        _captureTimer += Time.unscaledDeltaTime;
        if (_captureTimer >= captureInterval)
        {
            _captureTimer = 0f;
            CaptureActive();
        }

        _timer += Time.unscaledDeltaTime;
        if (_timer < interval)
            return;
        _timer = 0f;

        PushAll();
    }

    /// <summary>把当前正在查看的机器的实时值写进会话状态（切走后仍保留）。</summary>
    void CaptureActive()
    {
        var session = FindActiveSession(out int active);
        if (session == null || active < 0 || session.machines == null || active >= session.machines.Length)
            return;

        var state = session.machines[active];
        if (state == null)
            return;

        if (_drill != null) state.drillRpm = _drill.CurrentRpm;
        // 上报字段 a+2（索引 1）：主轴往复速度，单位 mm/s，语义 = 一个完整往复的平均速度
        // （行程 ÷ 半周期），面板大数字显示的也是这个值。正弦运动的峰值 = 该值 × π/2 ≈ 1.571，
        // 两端瞬时速度为 0，中点最大；网页/历史里若要比对"看着有多快"，请用平均值。
        if (_spindle != null) state.spindleSpeedMms = _spindle.AverageSpeedMms;
        if (_platform != null)
        {
            state.platformSpeed = _platform.speed;
            state.platformOffset = _platform.CurrentOffset;
        }
    }

    MachineSession FindActiveSession(out int activeIndex)
    {
        activeIndex = -1;

        var sessions = FindObjectsByType<MachineSession>(FindObjectsSortMode.None);
        MachineSession fallback = null;

        for (int i = 0; i < sessions.Length; i++)
        {
            var s = sessions[i];
            if (s == null) continue;
            if (fallback == null) fallback = s;
            if (!s.InSelect && s.CurrentIndex >= 0)
            {
                activeIndex = s.CurrentIndex;
                return s;
            }
        }

        return fallback;
    }

    void PushAll()
    {
        var session = FindActiveSession(out int active);
        float[] live = ReadLiveValues();

        // 进入过的机器才上报自己的数据，没进过的保持 0
        if (active >= 0 && active < Count)
            _visited[active] = true;

        for (int i = 0; i < Count; i++)
        {
            var snap = _snap[i];
            if (!_visited[i])
            {
                for (int k = 0; k < Fields; k++) snap[k] = 0f;
                Send(i + 1, snap);
                continue;
            }

            // 钻速 / 主轴 / 台面：以会话状态为准，切走后不回退
            if (session != null && session.machines != null &&
                i < session.machines.Length && session.machines[i] != null)
            {
                var st = session.machines[i];
                snap[0] = st.drillRpm;
                snap[1] = st.spindleSpeedMms;
                snap[2] = st.platformOffset.x * 1000f;
                snap[3] = st.platformOffset.y * 1000f;
                snap[4] = st.platformOffset.z * 1000f;
            }

            // 工艺 / 状态类只有正在查看的机器有实时值
            if (i == active)
            {
                for (int k = 5; k < Fields; k++)
                    snap[k] = live[k];
            }

            Send(i + 1, snap);
        }
    }

    /// <summary>读取当前场景里的实时参数（索引与上报字段一致）。</summary>
    float[] ReadLiveValues()
    {
        var v = new float[Fields];

        float sRpm = 0f, feed = 0f, ap = 0f, ae = 0f;
        int tool = 0;
        _cuttingAll = FindObjectsByType<CuttingParameters>(FindObjectsSortMode.None);
        for (int i = 0; i < _cuttingAll.Length; i++)
        {
            var c = _cuttingAll[i];
            if (c == null) continue;
            if (c.spindleRpm > sRpm) sRpm = c.spindleRpm;
            if (c.feedRateMmpm > feed) feed = c.feedRateMmpm;
            if (c.cutDepthMm > ap) ap = c.cutDepthMm;
            if (c.cutWidthMm > ae) ae = c.cutWidthMm;
            if (c.toolNumber > tool) tool = c.toolNumber;
        }

        _time = FindAnyObjectByType<MachineTimeController>();
        if (_time != null)
        {
            var slot = _time.CurrentSlotData;
            if (slot != null)
            {
                if (slot.spindleSpeedRpm > 0f) sRpm = slot.spindleSpeedRpm;
                if (slot.feedRateMmpm > 0f) feed = slot.feedRateMmpm;
                if (slot.cutDepthMm > 0f) ap = slot.cutDepthMm;
                if (slot.cutWidthMm > 0f) ae = slot.cutWidthMm;
                if (slot.toolNumber > 0) tool = slot.toolNumber;
                v[11] = slot.aAxisDeg;
                v[12] = slot.cAxisDeg;
            }
        }

        _pose = FindAnyObjectByType<FiveAxisPose>();
        if (_pose != null && v[11] == 0f && v[12] == 0f)
        {
            v[11] = _pose.CurrentADeg;
            v[12] = _pose.CurrentCDeg;
        }

        v[5] = sRpm;
        v[6] = feed;
        v[7] = ap;
        v[8] = ae;
        v[9] = tool;

        _oeeAll = FindObjectsByType<MachineOee>(FindObjectsSortMode.None);
        for (int i = 0; i < _oeeAll.Length; i++)
        {
            var o = _oeeAll[i];
            if (o == null) continue;
            if (o.Oee > v[13]) v[13] = o.Oee;
            if (o.Availability > v[14]) v[14] = o.Availability;
            if (o.Performance > v[15]) v[15] = o.Performance;
            if (o.Quality > v[16]) v[16] = o.Quality;
        }

        _healthAll = FindObjectsByType<MachineHealth>(FindObjectsSortMode.None);
        for (int i = 0; i < _healthAll.Length; i++)
        {
            var h = _healthAll[i];
            if (h == null) continue;
            if (h.BearingTempC > v[17]) v[17] = h.BearingTempC;
            if (h.VibrationRms > v[18]) v[18] = h.VibrationRms;
            if (h.SpindleServoLoad > v[19]) v[19] = h.SpindleServoLoad;
            if (h.ToolLifePercent > v[20]) v[20] = h.ToolLifePercent;
        }

        return v;
    }

    void Send(int machine, float[] s)
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        MachineBridge_Push(
            machine, s[0], s[1], s[2], s[3], s[4],
            s[5], s[6], s[7], s[8], (int)s[9],
            s[11], s[12],
            s[13], s[14], s[15], s[16],
            s[17], s[18], s[19], s[20]);
#else
        Debug.Log($"[report] m={machine} rpm={s[0]:F0} s={s[5]:F0} f={s[6]:F0} A={s[11]:F1} C={s[12]:F1} OEE={s[13]:F1}");
#endif
    }
}
