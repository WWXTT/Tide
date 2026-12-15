using System.Collections.Generic;
using UnityEngine;

namespace SynergyUI
{
    public sealed partial class BattleFieldView
    {
        /// <summary>模型池根（2026-12-14）：挂 _root 下，池中对象 SetActive(false) 隐藏；随战场视图 Dispose 一起销毁。
        /// 池键=MonsterModelResolver 返回的 prefab；只池化生物 prefab 模型（结界/占位胶囊不走此池）。</summary>
        private Transform ModelPoolRoot
        {
            get
            {
                if (_modelPoolRoot == null)
                {
                    var go = new GameObject("unit-model-pool");
                    go.transform.SetParent(_root, false);
                    go.transform.localPosition = Vector3.zero;
                    _modelPoolRoot = go.transform;
                }
                return _modelPoolRoot;
            }
        }

        /// <summary>从池取同 prefab 模型；无则返回 null（调用方 Instantiate）。返回对象仍 inactive、
        /// 尚未挂到 wrapper（调用方负责挂载/位姿/激活，激活时 HumanoidUnitAnimator.OnEnable 重新就绪）。</summary>
        private GameObject TakeUnitModel(GameObject prefab, Transform wrapper, out bool reused)
        {
            reused = false;
            if (prefab == null || !_modelPools.TryGetValue(prefab, out var stack)) return null;
            while (stack.Count > 0)
            {
                var m = stack.Pop();
                if (m == null) continue;
                m.transform.SetParent(wrapper, false);
                reused = true;
                return m;
            }
            return null;
        }

        /// <summary>单位离场归还模型（2026-12-14）：先复位动画状态机（清死亡/横置/随机序列），模型脱离
        /// wrapper、失活入池；wrapper 随后仍按原路径销毁（其子件读数/图标/脚下牌也随之销毁）。池满则
        /// 不接管，模型随 wrapper 一起销毁。</summary>
        private void ReturnUnitModel(UnitVisual v)
        {
            if (v == null || v.Model == null || v.ModelPrefab == null) return;
            if (!_modelPools.TryGetValue(v.ModelPrefab, out var stack))
            {
                stack = new Stack<GameObject>();
                _modelPools[v.ModelPrefab] = stack;
            }
            if (stack.Count >= UnitModelPoolCap) return;

            v.Anim?.ResetForReuse();
            var model = v.Model;
            model.transform.SetParent(ModelPoolRoot, false);
            model.SetActive(false);
            stack.Push(model);
            v.Model = null;
            v.Anim = null;
        }
    }
}
