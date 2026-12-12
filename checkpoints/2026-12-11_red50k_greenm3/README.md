# 2026-12-11 备份（红 50k + 绿 M3 基线）

- `red_bc_rl50k_best/`：`n0_s2_e2_redbc_rl50k__47__1796928003/best`（step 25,600）。
  red|red（argmax）：12.8k 18/48（37.5%）、**25.6k 32/48（66.7%）**、38.4k 29/48（60.4%）；
  基线 0–2%。末段 49.6k 回退（red 格 42.9/43.3），不要 final，用 25.6k best。
- `green_m3_baseline/`：`n0_s2_e2_m3teach25k__47__1796894699/best`（step 12,800）。
  m3 probe（argmax + 闸 113/97）：64.5% 胜 / 64.5% T5 落地；闸外 argmax 26.5%。
- `red_bc_model/`：全步红 BC（top1 0.727/0.730；PlayCard 83/81、Attack 52/53、HeroSkill 2.6/11.1）。
- 红 50k best 的绿 M3 probe：**T5 阿格洛斯 0.5%**（红训灾难性遗忘；绿必须用 M3 基线）。
- 代码：`Tide/.ztmp/code_backup_20261211.patch`（git diff HEAD）+ `.ztmp/docs_backup_20261211/`。
- 现状：红/绿分 checkpoint 部署；三色混训从红 50k best 起（模型三色 + 绿 M3 课程），目标一个网络吃三色。
