using UnityEngine;
using Tide.HotUpdate;
using Object = UnityEngine.Object;

namespace SynergyUI
{
    /// <summary>
    /// 生物脚下卡背指示牌（2026-11-03 用户定案·横置视觉改版）：每只生物模型脚下常驻一张平贴
    /// 卡背（竖版 344:512），可用=竖直、横置=原地旋 90°（平滑转向）——横置状态由卡面朝向表达，
    /// 旧口径「未横置=脚下扩散波常亮」同日退役（波改为目标选择期的候选区域专属标志，
    /// 见 BattleTileFx.SetUnitGlow 注释；史：2026-10-13 卡背退役定案由此翻案）。
    ///
    /// 面片=Element.prefab 平贴四边形（与假影/瞄准面片同管线同模板），材质=BattleCardBack_Back_Mat
    /// 直引（与 3D 牌堆顶面同观感，零落盘资产）。
    ///
    /// 挂点（2026-12-15 用户定案）：卡背**不挂在模型/单位 wrapper 下**，Attach 时直接挂到 wrapper 的
    /// 父节点（战场根），与单位模型根同级；攻击/守卫演出完全不继承模型层级的位移、转向。效果发动
    /// 浮起（SetFollow）改为手动跟随 wrapper 的位姿/缩放，同样不改变父子层级。
    /// 钉格口径（2026-12-13 用户定案「模型动画时，脚下的卡不挪动」）：位姿每帧按「所在地块顶面+
    /// 数据格心」直写世界位姿（同生物箭头/格面读数——数据格迁移才跟随，对账调 Repin）；旧口径
    /// （XZ 跟随 wrapper + 本地朝向 slerp）只留两处：① 效果发动浮起扩张期间（SetFollow）② 建时
    /// 查不到地块的降级（无钉点可写）。地块自身的下沉/浮起（按压反馈、拼装落位）照旧跟随——钉点
    /// 每帧取自地块。生命周期由 BattleFieldView 显式 DestroyCardPlate 清理（不再随 wrapper 销毁）。
    /// 2026-12-14 用户再定案「行动后横置」：演出 hold 期间世界朝向钉住（仍记录 SetTapped 目标），
    /// 最后一张 hold 票释放后才平滑转向——生物出击/守卫移动中卡不跟着扭。注意 hold 期间也要每帧
    /// 回写冻结的世界朝向：父 wrapper 在演出中会转，只跳过旋转会让卡背被父节点带着转。
    /// 依赖缺失告警一次降级为不显示，不阻塞对局（UnitBlobShadow 同口径）。
    ///
    /// 调参：规格参数在 CardPlateMetrics（2026-11-15 起与地牌面片共读单源），Play 中
    /// execute_code 直改即时生效（如 SynergyUI.CardPlateMetrics.Width = 0.6f;），满意后写回缺省。
    /// </summary>
    public class UnitCardPlate : MonoBehaviour
    {
        private const string ElementPrefabPath = "Assets/Art/Prefab/Element.prefab";
        private const string CardBackMatPath = "Assets/Art/Materials/BattleCardBack_Back_Mat.asset";

        // 可调参数已迁 CardPlateMetrics（2026-11-15 地牌长条定案：与 LandStripFx 面片共读单源）——
        // Width/LiftY/TurnTime/Portrait/Landscape 全部改引该类

        private static GameObject _prefab;
        private static Material _mat;

        private Transform _tile;          // 钉住的地块（BattleTileFx.TileOf；tile 原点=顶面）——null=无钉点（建时缺件，降级）
        private Transform _wrapper;       // 所属单位根（仅 SetFollow 浮起跟随读它；常态卡背与它同级）
        private Vector3 _pinOffsetXZ;     // 数据格心相对地块原点的水平偏移（建时/Repin 按格心公式算，不读 wrapper 当前位）
        private Vector3 _followLocalPos;  // 浮起跟随起点（相对 wrapper 的本地坐标，SetFollow 捕获）
        private Quaternion _followLocalRot = Quaternion.identity; // 浮起跟随起点（相对 wrapper 的本地朝向）
        private Vector3 _followLocalScale = Vector3.one;         // 浮起跟随起始本地缩放（相对 wrapper，含父级缩放折算）
        private float _baseScale = 1f;    // 预制体烘焙尺寸（Width 换算基准）
        private bool _tapped;
        private bool _holdTapped;         // 行动演出持有（2026-12-14）：横置转向冻结——等生物演出收口后再转
        private Quaternion _heldWorldRotation; // hold 期间钉住的世界朝向（防父 wrapper 攻击转向带动卡背）
        private bool _visible = true;
        private bool _follow;             // 跟随态（效果发动浮起扩张期）：不写世界位姿，随 wrapper 走
        private Renderer _rend;
        private Renderer _glow;           // 卡面高亮覆盖片（效果发动期惰性建，见 EnsureGlow；建成默认隐藏）

        /// <summary>卡面高亮覆盖片抬离卡面的距离（世界单位，防叠面闪）。</summary>
        private const float GlowLiftWorld = 0.004f;

        /// <summary>在单位 wrapper 的父节点（战场根）建卡背（与模型根同级，不挂模型下；幂等：已有即返；
        /// 依赖缺失返 null 降级）。x/z=建时格坐标（钉格锚——位姿取自该地块）。</summary>
        public static UnitCardPlate Attach(Transform wrapper, int x, int z)
        {
            if (wrapper == null) return null;
            var existing = wrapper.GetComponentInChildren<UnitCardPlate>();
            if (existing != null) return existing;
            if (!EnsureDeps()) return null;

            var parent = wrapper.parent != null ? wrapper.parent : wrapper;
            var go = Object.Instantiate(_prefab, parent, false);
            go.name = "fx-card-plate";
            var col = go.GetComponent<Collider>();
            if (col != null) Object.Destroy(col); // 不吃射线：格点击/单位悬停路由不被截胡（假影同口径）
            var rend = go.GetComponent<MeshRenderer>();
            rend.sharedMaterial = _mat;
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            rend.receiveShadows = false;

            var self = go.AddComponent<UnitCardPlate>();
            self._baseScale = go.transform.localScale.x;
            self._rend = rend;
            self._wrapper = wrapper;
            self.Repin(x, z);
            self.transform.rotation = CardPlateMetrics.Portrait;
            self.ApplyVisual(); // 建=即对齐当前参数（尺寸/贴地）
            return self;
        }

        /// <summary>数据格迁移（对账驱动）：改钉新地块——与格面读数 ReparentStats 同口径：数据格已迁
        /// 即重钉，不等演出（演出持有中 wrapper 没动，卡牌已到新格）。查不到地块=无钉点降级。</summary>
        public void Repin(int x, int z)
        {
            _tile = BattleTileFx.TileOf(x, z);
            _pinOffsetXZ = _tile != null
                ? Flat(BattleBoardGrid.WorldPositionOf(x, z) - _tile.position)
                : Vector3.zero;
        }

        /// <summary>横置态写入（对账驱动）：true=转向横置，false=竖直。朝向在 LateUpdate 平滑到位。</summary>
        public void SetTapped(bool tapped) => _tapped = tapped;

        /// <summary>行动演出持有（2026-12-14 用户定案「行动后横置」）：true=冻结当前朝向，只记录
        /// SetTapped 目标；释放（false）后由 LateUpdate 平滑转向——攻击/守卫飞行期间卡不跟着扭。
        /// 冻结时仍每帧把世界朝向钉回入场朝向：父 wrapper 在演出中会转，单纯跳过旋转会让卡背跟着转。</summary>
        public void SetTappedHold(bool hold)
        {
            if (hold == _holdTapped) return;
            if (hold) _heldWorldRotation = transform.rotation; // hold 起点当前世界朝向（通常=竖直）
            _holdTapped = hold;
        }

        /// <summary>显隐（死亡隐藏/复活恢复；对账驱动）。</summary>
        public void SetVisible(bool visible) => _visible = visible;

        /// <summary>销毁卡背（BattleFieldView 清理单位时调——卡背常态挂在战场根、不在 wrapper 下，
        /// 不再随 wrapper 销毁，必须由单位清理口显式释放）。</summary>
        public void DestroyPlate()
        {
            if (this == null) return;
            if (Application.isPlaying) Object.Destroy(gameObject);
            else Object.DestroyImmediate(gameObject);
        }

        /// <summary>跟随开关（效果发动浮起扩张演出驱动，见 BattleFieldView.ActivateFx.cs）：true=进入
        /// 跟随态（手动跟随 wrapper 抬升/放大，保持「整体浮起含脚下卡」；**不改变父子层级**）；
        /// false=回钉数据格。位置/朝向/缩放全部按 wrapper 当前变换从捕获的本地基准重算，不依赖父子继承。</summary>
        public void SetFollow(bool follow)
        {
            if (_follow == follow) return;
            if (follow && _wrapper != null)
            {
                _followLocalPos = _wrapper.InverseTransformPoint(transform.position);
                _followLocalRot = Quaternion.Inverse(_wrapper.rotation) * transform.rotation;
                var ws = _wrapper.lossyScale;
                var ls = transform.lossyScale;
                _followLocalScale = new Vector3(
                    ls.x / (Mathf.Abs(ws.x) > 1e-4f ? ws.x : 1f),
                    ls.y / (Mathf.Abs(ws.y) > 1e-4f ? ws.y : 1f),
                    ls.z / (Mathf.Abs(ws.z) > 1e-4f ? ws.z : 1f));
            }
            _follow = follow;
        }

        /// <summary>卡面高亮覆盖片（效果发动浮起扩张用，见 BattleFieldView.ActivateFx.cs）：惰性建一张与卡面
        /// 同朝向的 Quad 叠在卡面上方（沿法线抬 GlowLiftWorld 防叠面），父=本件——卡面钉格/跟随、横置转向、
        /// 随 wrapper 抬升放大全部自动同步。四边按材质 _Margin 外扩（溢光要画出卡面之外，Tide/BattleActivateGlow
        /// 口径）。缺材质/缺网格返 null（演出侧只做浮起不高亮）。建成默认隐藏（Renderer.enabled=false），
        /// 显隐与明暗由演出侧逐帧写 Renderer.enabled + MPB。</summary>
        public Renderer EnsureGlow(Material mat)
        {
            if (_glow != null) return _glow;
            if (mat == null) return null;
            var mf = GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) return null;
            float margin = Mathf.Clamp(mat.GetFloat("_Margin"), 0f, 0.5f);
            var go = new GameObject("fx-activate-glow");
            go.transform.SetParent(transform, false);
            // Quad 面朝本地 −Z：本地 −Z 即卡面法线（平贴后朝上）；抬升按本件 Z 向世界缩放换算
            go.transform.localPosition = new Vector3(0f, 0f,
                -GlowLiftWorld / Mathf.Max(1e-4f, Mathf.Abs(transform.lossyScale.z)));
            go.transform.localScale = new Vector3(1f + 2f * margin, 1f + 2f * margin, 1f);
            go.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.enabled = false;
            _glow = r;
            return _glow;
        }

        /// <summary>按当前参数对齐本件（尺寸/显隐；贴地与朝向见 LateUpdate）。LateUpdate 每帧调用=
        /// 热调即时生效；编辑态（无帧循环）可显式调用对齐。显隐只关 Renderer——不能 SetActive(false)
        /// （组件失活 LateUpdate 停跑，复活 SetVisible(true) 将永不生效）。</summary>
        private void ApplyVisual()
        {
            float w = Mathf.Max(0.05f, CardPlateMetrics.Width);
            var scale = Vector3.one * (w / _baseScale);
            scale.y = scale.x * CardPlateMetrics.Aspect; // 四边形局部 Y=贴地后的长边（竖版高）
            transform.localScale = scale;
            if (_rend != null) _rend.enabled = _visible;
        }

        private void LateUpdate()
        {
            ApplyVisual();
            if (_follow)
            {
                // 浮起跟随：手动套用 wrapper 的位移/转向/缩放，保持卡背仍挂战场根（与模型同级）
                if (_wrapper == null) return;
                transform.position = _wrapper.TransformPoint(_followLocalPos);
                transform.rotation = _wrapper.rotation * _followLocalRot;
                var ws = _wrapper.lossyScale;
                var desiredWorld = new Vector3(ws.x * _followLocalScale.x, ws.y * _followLocalScale.y, ws.z * _followLocalScale.z);
                var home = transform.parent;
                var hs = home != null ? home.lossyScale : Vector3.one;
                transform.localScale = new Vector3(
                    desiredWorld.x / (Mathf.Abs(hs.x) > 1e-6f ? hs.x : 1f),
                    desiredWorld.y / (Mathf.Abs(hs.y) > 1e-6f ? hs.y : 1f),
                    desiredWorld.z / (Mathf.Abs(hs.z) > 1e-6f ? hs.z : 1f));
                return;
            }
            // 钉格态：世界位姿直写——wrapper 本帧的演出位移/转向不体现在卡牌上（每帧 LateUpdate
            // 压回钉点；渲染前最后一笔是这里）。无钉点降级时位置留在本地。
            if (_tile != null)
                transform.position = _tile.position + _pinOffsetXZ + Vector3.up * Mathf.Max(0f, CardPlateMetrics.LiftY);
            if (_holdTapped)
            {
                // 演出 hold：世界朝向钉回冻结值——不能只跳过旋转，否则父 wrapper 的攻击转向会带着卡背转
                transform.rotation = _heldWorldRotation;
                return;
            }
            var target = _tapped ? CardPlateMetrics.Landscape : CardPlateMetrics.Portrait;
            float k = CardPlateMetrics.TurnTime <= 0f ? 1f : Mathf.Clamp01(Time.deltaTime / CardPlateMetrics.TurnTime);
            if (_tile == null)
            {
                // 无钉点降级：位置留在本地，朝向在本地口径平滑转到目标
                transform.localRotation = k >= 1f ? target : Quaternion.Slerp(transform.localRotation, target, k);
                return;
            }
            transform.rotation = k >= 1f ? target : Quaternion.Slerp(transform.rotation, target, k);
        }

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        private static bool EnsureDeps()
        {
            if (_mat != null && _prefab != null) return true;
            if (_prefab == null)
            {
                _prefab = HotUpdateAssets.Load<GameObject>("Element", ElementPrefabPath);
                if (_prefab == null) { Debug.LogWarning("[UnitCardPlate] Element.prefab 缺失——卡背降级为不显示"); return false; }
            }
            if (_mat == null)
            {
                _mat = HotUpdateAssets.Load<Material>("BattleCardBack_Back", CardBackMatPath);
                if (_mat == null) { Debug.LogWarning("[UnitCardPlate] BattleCardBack_Back_Mat 缺失——卡背降级为不显示"); return false; }
            }
            return true;
        }
    }
}
