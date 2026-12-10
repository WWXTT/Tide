using System;
using System.Collections.Generic;
using Tide.HotUpdate;
using UnityEngine;

namespace SynergyUI.Dialogue
{
    /// <summary>
    /// 主界面对话配音播放器（2026-12-08）：按行配置的 voice 名加载
    /// <c>Assets/Audio/Voice/Amy/&lt;voice&gt;.mp3</c> 并播放，音量走 Voice 总线（随 Master）。
    ///
    /// 口型不在这里算：首次播放时把 AudioSource 交给 <see cref="Live2DTalkBridge.BindVoice"/>，
    /// 由 AOT 侧 <c>CubismCharacterDriver</c> 每帧取该源 RMS 驱动嘴部；这里只负责
    /// “播完/停掉/关闭时把嘴归零”——驱动只在音源播放时更新目标，不归零会停在最后一帧。
    ///
    /// UI 只绑定不生成（2026-12-08 用户定案）：本组件与 amy-voice 子节点的 AudioSource 都烘焙在
    /// <c>Assets/Art/Prefab/panel-dialogue.prefab</c>（点击立绘后由主菜单实例化该预制体），代码只按名绑定、
    /// 不 AddComponent、不 new GameObject；预制体缺 amy-voice/AudioSource 时只报错并回落纯文字。
    /// 面板收起时 OnDisable 停声。缺配音文件只记一次日志，对话照常走文字。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AmyVoicePlayer : MonoBehaviour
    {
        /// <summary>配音目录（编辑器 AssetDatabase 兜底路径；YooAsset 地址=文件名，Audio 组）。
        /// internal：变身配音（Live2DTalkBridge.TransformForm）与行配音同目录同口径。</summary>
        internal const string VoiceFolder = "Assets/Audio/Voice/Amy/";

        /// <summary>预制体烘焙的音源节点名（AudioSource 挂在 panel-dialogue 的这个子节点上）。</summary>
        private const string VoiceNodeName = "amy-voice";

        private readonly Dictionary<string, AudioClip> _clips =
            new Dictionary<string, AudioClip>(StringComparer.Ordinal);

        private readonly HashSet<string> _missLogged = new HashSet<string>(StringComparer.Ordinal);

        private AudioSource _source;
        private bool _playing;
        private bool _bound;
        private float _startedAt;

        /// <summary>是否正在出声（含尚未被 Unity 音频线程标记 isPlaying 的起播帧）。</summary>
        public bool IsPlaying => _playing && _source != null && _source.isPlaying;

        /// <summary>播一行配音；voice 空/文件缺失/音源缺席返回 false（调用方回落纯文字）。</summary>
        public bool Play(string voice)
        {
            Stop();
            if (string.IsNullOrEmpty(voice)) return false;

            var clip = Load(voice);
            if (clip == null) return false;
            if (!EnsureSource()) return false;

            if (AudioService.VoiceGroup != null) // 服务晚于本玩家启动时补一次路由
                _source.outputAudioMixerGroup = AudioService.VoiceGroup;
            if (!_bound) _bound = Live2DTalkBridge.BindVoice(_source); // 立绘可能晚于对话框创建，每次重试
            _source.clip = clip;
            _source.Play();
            _playing = true;
            _startedAt = Time.unscaledTime;
            return true;
        }

        /// <summary>停声并归零口型（切行/关闭/面板收起）。</summary>
        public void Stop()
        {
            if (_source != null && _source.isPlaying) _source.Stop();
            _playing = false;
            Live2DTalkBridge.SetMouth(0f);
        }

        private void Update()
        {
            if (!_playing || _source == null || _source.isPlaying) return;
            if (Time.unscaledTime - _startedAt < 0.1f) return; // 起播首帧 isPlaying 可能还没翻上来
            _playing = false;
            Live2DTalkBridge.SetMouth(0f); // 自然播完：驱动不归零的话嘴会停在最后一帧
        }

        private void OnDisable() => Stop();

        private void OnDestroy() => Stop();

        /// <summary>绑定预制体烘焙的 amy-voice 音源（只绑定不创建）；缺席=预制体配置错误，报错并返回 false。</summary>
        private bool EnsureSource()
        {
            if (_source != null) return true;

            var node = transform.Find(VoiceNodeName);
            _source = node != null ? node.GetComponent<AudioSource>() : null;
            if (_source == null)
            {
                Debug.LogError($"[MainDialogue] panel-dialogue 预制体缺 {VoiceNodeName} 节点或其 AudioSource，"
                    + "配音不可用（文字照常）——音源应烘焙在 Assets/Art/Prefab/panel-dialogue.prefab");
                return false;
            }

            // 一次性把运行时口径写进烘焙音源（非视觉参数，允许代码设置）
            _source.playOnAwake = false;
            _source.loop = false;
            _source.spatialBlend = 0f; // 2D：对话语音不随位置衰减
            _source.ignoreListenerPause = true; // 与教学配音同口径：暂停期也继续（主菜单本就不暂停）
            _source.outputAudioMixerGroup = AudioService.VoiceGroup; // 混音器缺失=null 直连，不阻塞
            return true;
        }

        private AudioClip Load(string voice)
        {
            if (_clips.TryGetValue(voice, out var cached)) return cached;

            var clip = HotUpdateAssets.Load<AudioClip>(voice, VoiceFolder + voice + ".mp3");
            _clips[voice] = clip; // null 也缓存：缺文件不反复加载
            if (clip == null && _missLogged.Add(voice))
                Debug.Log($"[MainDialogue] 配音缺失（文字照常）：{VoiceFolder}{voice}.mp3");
            return clip;
        }
    }
}
