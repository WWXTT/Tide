# M3 基线（2026-12-10）

- 来源：`logs/n0_s2_e2_m3teach25k__47__1796894699/best`（step 12,800 / update 25）。
- 配置：prefix 3（脚本 M2 → 模型 M3）、guide mode 4（0–10k）、teacher CE 0.1、mode 3/4 尾段关、
  argmax 评估；seed 47；init n0。
- 读数（同一个 checkpoint）：
  - `m3` probe（argmax + key 闸 113/97，绿×红，200 局）：**胜 129/200（64.5%）**，T5 落地 129/200（64.5%）。
  - `eval_checkpoint --argmax`（prefix 3，闸外，绿×红，200 局）：**胜 53/200（26.5%；P1 20.4% / P2 32.4%）**。
  - 同 checkpoint 采样口径：31/200（15.5%）。
- 用途：后续课程/对照的基线。本目录权重只读，不再训练。
