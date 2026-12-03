// ---------------------------------------------------------------------------
// Unity -> 网页 的唯一出口。参数顺序必须与 Assets/Scripts/MachineReporter.cs
// 里 MachineBridge_Push 的 DllImport 声明一致（共 21 个）。单位说明：
//   a  machine         1..3，机器号
//   b  drillRpm        RPM      钻头自转速度
//   c  spindleSpeedMms mm/s     主轴左右往复的【平均速度】(行程 ÷ 半周期)
//                               峰值 = c × π/2 ≈ 1.571；两端瞬时速度 = 0、中点最大
//                               暂停时保持最后值；非当前机器是上次切换时的快照
//   d,e,f              mm       载物台偏移 XYZ (Unity 米 × 1000)
//   g  spindleRpm      RPM      主轴转速 (工艺参数)
//   h  feedMmpm        mm/min   进给速度
//   i  apMm / j aeMm   mm       切削深度 / 切削宽度
//   k  tool            1..n     刀号
//   l  aDeg / m cDeg   deg      A 轴 / C 轴角度
//   n  oee             %        综合效率
//   o  availability    %        可用率
//   p  performance     %        性能率
//   q  quality         %        合格率
//   r  tempC           °C       主轴轴承温度
//   s  vibrationMmS    mm/s     振动 RMS
//   t  spindleLoadPct  %        主轴伺服负载
//   u  toolLifePct     %        刀具剩余寿命
// ---------------------------------------------------------------------------
mergeInto(LibraryManager.library, {
  MachineBridge_Push: function (a, b, c, d, e, f, g, h, i, j, k, l, m, n, o, p, q, r, s, t, u) {
    try {
      if (typeof window.__pushMachine === "function") {
        window.__pushMachine(a, b, c, d, e, f, g, h, i, j, k, l, m, n, o, p, q, r, s, t, u);
      }
    } catch (err) {
      console.warn("MachineBridge_Push failed", err);
    }
  }
});
