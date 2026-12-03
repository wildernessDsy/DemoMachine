using UnityEngine;

/// <summary>
/// 全局“暂停”闸门 —— 机床上所有会动的东西（主轴往复、钻头自转、A/C 转台、载物台）
/// 以及由它们派生的参数量值（温度、振动、伺服负载、刀具寿命…）都从这里统一判断。
///
/// 以下任一情况视为暂停：
///   1. Esc 暂停菜单 / 选机界面：PauseMenu 会把 Time.timeScale 设成 0；
///   2. 左下角时钟面板上的 Pause 按钮：MachineTimeController.IsPaused（时间会被冻住，
///      但 Time.timeScale 仍是 1，所以各脚本必须自己问这里）。
///
/// 恢复（Resume）后所有运动从停下的位置接着走 —— 位置、相位都不重置，
/// 因为各脚本只是在推进前 return，并没有清状态。
/// </summary>
public static class MotionGate
{
    static MachineTimeController _time;
    static float _nextLookup;

    /// <summary>当前是否处于暂停（时间冻结）状态。</summary>
    public static bool IsPaused
    {
        get
        {
            if (Time.timeScale <= 0f)
                return true;

            if (_time == null && Time.unscaledTime >= _nextLookup)
            {
                _nextLookup = Time.unscaledTime + 1f;
                _time = UnityEngine.Object.FindAnyObjectByType<MachineTimeController>();
            }

            return _time != null && _time.IsPaused;
        }
    }
}
