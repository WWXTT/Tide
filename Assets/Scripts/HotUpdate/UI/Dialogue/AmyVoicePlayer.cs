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
    /// 挂在 panel-dialogue 上（MainMenuScreen 建对话框时 AddComponent）；面板收起时 OnDisable
    /// 停声。缺文件只记一次日志，对话照常走文字。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AmyVoicePlayer : MonoBehaviour
    {
        /// <summary>配音目录（编辑器 AssetDatabase 兜底路径；YooAsset 地址=文件名，Audio 组）。</summary>
        private const string VoiceFolder = "Assets/Audio/Voice/Amy/";

        private readonly Dictionary<string, AudioClip> _clips =
            new Dictionary<string, AudioClip>(StringComparer.Ordinal);

        private readonly HashSet<string> _missLogged = new HashSet<string>(StringComparer.Ordinal);

        private AudioSource _source;
        private bool _playing;
        private bool _bound;
        private float _startedAt;

        /// <summary>当前 clip 时长（秒；无 clip=0）。对话控制器用它把打字间隔摊到整段配音上。</summary>
        public float ClipLength => _source != null && _source.clip != null ? _source.clip.length : 0f;

        /// <summary>是否正在出声（含尚未被 Unity 音频线程标记 isPlaying 的起播帧）。</summary>
        public bool IsPlaying => _playing && _source != null && _source.isPlaying;

        /// <summary>播一行配音；voice 空/文件缺失返回 false（调用方回落纯文字）。</summary>
        public bool Play(string voice)
        {
            Stop();
            if (string.IsNullOrEmpty(voice)) return false;

            var clip = Load(voice);
            if (clip == null) return false;

            EnsureSource();
            if (AudioService.VoiceGroup != null) // 服务晚于本玩家启动时补一次路由
                _source.outputAudioMixerGroup = AudioService.VoiceGroup;
            if (!_bound) _bound = Live2DTalkBridge.BindVoice(_source); // 立绘可能晚于对话框创建，每次重试
            _source.clip = clip;
            _source.Play();
            _playing = true;
            _startedAt = Time.unscaledTime;
            return true;
        }

        /// <summary>停声并归零口型（切行/跳过/关闭/面板收起）。</summary>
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

        private void EnsureSource()
        {
            if (_source != null) return;

            // 独立子节点：不碰 panel 上可能已有的 AudioSource，也不改 UI 节点的组件组成
            var go = new GameObject("amy-voice", typeof(RectTransform));
            go.transform.SetParent(transform, false);
            _source = go.AddComponent<AudioSource>();
            _source.playOnAwake = false;
            _source.loop = false;
            _source.spatialBlend = 0f; // 2D：对话语音不随位置衰减
            _source.ignoreListenerPause = true; // 与教学配音同口径：暂停期也继续（主菜单本就不暂停）
            _source.outputAudioMixerGroup = AudioService.VoiceGroup; // 混音器缺失=null 直连，不阻塞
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
