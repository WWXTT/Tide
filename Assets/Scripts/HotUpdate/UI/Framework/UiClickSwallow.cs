using UnityEngine;
using UnityEngine.EventSystems;

namespace SynergyUI
{
    /// <summary>
    /// 吞指针点击（非视觉组件，2026-12-09）：挂在「嵌在一个 Button 内部的面板」节点上，截断指针事件
    /// 向父级 Button 冒泡。
    ///
    /// 原理：uGUI 的事件分发不看中间节点的 Raycast Target——射线只决定命中哪个 Graphic，命中后
    /// <c>ExecuteEvents</c> 从命中对象**逐级向上**找第一个实现了指针接口的组件并就地处理。面板自身
    /// 没有处理器时，面板底板/标题/标签/留白上的点击会一路冒泡到父级 Button 的 onClick
    ///（典型：全屏「点背景关闭」按钮里嵌着设置面板）。实现 <see cref="IPointerClickHandler"/>
    /// 即截断点击；同时实现按下/抬起，父级 Button 不再进入按压态（底板不闪按压色）。
    ///
    /// 面板内的滑条/开关/按钮/输入框自带处理器，命中它们时在到达本节点前就已处理，不受影响。
    /// 依赖宿主背景图开启 Raycast Target：留白处要命中宿主（或其后代）才会走到本节点——
    /// 宿主无射线时点击直接落到更下层的父级按钮上。
    ///
    /// 挂载：可烘焙进预制体（类名=文件名），也可由代码补挂（幂等）。先例：
    /// BattleLogController.ClickSwallow（展开的日志面板不触发 btn-log 收起，同一机制）。
    /// </summary>
    public sealed class UiClickSwallow : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerClickHandler
    {
        public void OnPointerDown(PointerEventData eventData) { }
        public void OnPointerUp(PointerEventData eventData) { }
        public void OnPointerClick(PointerEventData eventData) { }
    }
}
