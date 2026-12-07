DSH 的每个会话都完整保存在磁盘：

%USERPROFILE%\.dsh\sessions\<workspace>\<session-id>\session.v4.jsonl.zstd
这是一个逐年追加的多帧 zstd 事件流（不是单个压缩包）。不需要 Web API，也不需要 token，直接按只读方式读文件，就能拿到用户消息、助手回复、工具调用和轮次结束原因。并行会话就是同一 workspace 下不同的 session 目录；活跃会话也能读，写到哪读到哪（最坏滞后一个事件帧）。

方法（三步）
列会话，确认 id 和标题：
powershell


.\.ztmp\read-session.cmd list --workspace Tide
输出：最后写入时间、session-id、标题、首条消息、用户消息数、大小。

读摘要，按轮次输出「用户 / 助手 / 工具统计 / 结束原因」：
powershell


.\.ztmp\read-session.cmd read 9ac23292 --max-chars 800
--mode transcript：完整工具调用与结果
--mode json：结构化输出，便于再处理
--out 文件：把结果写入磁盘
--tools：摘要里展开每次工具调用
在新会话里使用：把输出直接贴给当前 agent，或让 agent 执行上面的命令读取；无需切换窗口。
关键处理
多帧边界：按 zstd magic 扫描帧；如果压缩数据里恰好出现 magic，解压失败就顺延到下一个边界。
过滤注入上下文：source.kind 为 agent-instructions / runtime-context / skill-catalog / time-context / tool-jobs / goal 的 user 角色消息不是人说的，已排除；只保留 kind=user。
排队消息归位：agent/inbox/spliced（target=next-turn）归到下一轮，避免用户消息错位到上一轮。
尾帧容错：活跃会话最后半个 frame 未写完时直接跳过，不报错。
实测
Tide 工作区当前 229 个会话，最近的并行会话：

会话	标题
session-3dd7d1fa	并行对话总结方法（本会话）
session-277c89bb	绿预组执行器缺陷清单执行
session-aeda6b96	M2训练问题排查
session-9ac23292	MemoryPack netstandard 2.1 报错含义
实际读取 9ac23292：轮次 1 用户问 MemoryPack.Core 从 Packages 挪到 Plugins 后报 Roslyn analyzer 错误，被用户中止；轮次 2 助手结论是——Unity 把带 RoslynAnalyzer 标签的 dll 当分析器加载，分析器只允许引用 netstandard 2.0，而 MemoryPack.Core 是 netstandard 2.1，因此报错；工具用了 web_search / web_fetch / grep，轮次正常结束。

边界
只读安全：读取不会影响对方会话；但不要用 dsh headless --session-id 对正在跑的会话二次 resume，那会往同一 session 写入，有冲突风险。
目前只解析 v4 格式（当前版本）；DSH 升级存储格式后需要跟着改。
跨 workspace 就不加 --workspace，会列出全部会话。
工具文件：read-session.js 和 read-session.cmd，都在 .ztmp 下（按项目约定，临时与工具脚本放这里）。