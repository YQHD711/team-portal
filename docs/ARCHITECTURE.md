# 雏鹰之翼航模队管理系统 — 架构设计文档

> 创建: 2026-06-22 | 更新: 2026-12-06（main = `4410675`） | 状态: 已上线 v1.1

---

## 一、产品定位

"雏鹰之翼"航模队管理与运营系统，独立于 OpenDeepWiki（参考其文档处理模式）。

**核心功能:**
- 知识库: 队员手册、调参指南、竞赛规则（MDX 渲染 + 代码高亮 + Mermaid 流程图）
- 零件库存: 索引、A/B/C 等级可见性、库位布局、领用归还、盘点、报损、采购
- 电池借还: 单件台账、扫码借还、流水、超时提醒、标签直连打印
- 飞行日志: .tlog 解析 + recharts 可视化
- AI 助手: 问答搜索（DeepSeek API SSE 流式）+ 实时库存（按等级过滤）
- 管理后台: 用户/部门/资料/考核/邀请码/日志/备份/设备 + **可配置权限矩阵（44 点）**
- 内容管理: 界面文案（66 条）与使用引导（27 条）后台可编辑/预览，未覆盖回落代码默认
- 标签打印: 精臣 K3W 直连打印（物料/库位/电池）；系统不提供导出 PDF / 浏览器打印
- 文档上传: PDF/DOCX/MD 自动提取文本入库

**角色系统（2026-12 更新：可配置权限矩阵）:**

> 角色仍是 admin / 部长 / member 三种，但具体权限由 **44 个权限点**的矩阵决定（管理端「权限管理」可调）。
> 默认值：member 18、部长 35、admin 44；数据库只存覆盖值，恢复默认 = 删覆盖行。
> 每个权限点同时注册 `perm:<key>` 授权策略，前端菜单/按钮与后端端点读同一矩阵。

| 角色 | 默认权限范围 |
|---|---|
| admin | 全部功能。另独享：系统设置 / 系统日志 / 回收站 / 备份恢复 / 云存储 / AI 管理员（只读运维助手）、部门增删改、添加/删除队员、邀请码全量、领用管理员终审 |
| 部长（按部门） | 组织架构/盘点/档案等**只在本部门内自主**：可编辑本部门任何非 admin（含同部门部长、自己）的账号（角色 member↔部长、可调部门）、盘点管理权（仅自己发起的）；可生成并管理自己发出的邀请码。**不可**：见/动其它部门与未分配成员、触碰 admin、授予 admin、进 6 个 admin-only 管理页 |
| member | 查看公共仪表盘/库存、发起领用与采购申请（走审批）、提交自己的盘点任务（仅进行中）、编辑自己档案的自填字段 |

> 前端 `/admin` 导航按角色收敛；`/api/admin/logs`、`/api/admin/trash`、部门写接口、users 增/删为 AdminOnly，users 改由后端按“部长本部门内、不可 admin”校验。

---

## 二、技术架构

```
浏览器
  │
  ▼
Next.js 前端 (web/)           DeepSeek API（C# 直连）
  │ 独立项目                      │
  │ Tailwind CSS 4 + Radix UI    │
  │ recharts + mermaid           │
  │ MDX 渲染                     │
  ▼                              │
ASP.NET Core 后端 (src/TeamPortal/)
  │ Minimal API :8080
  │ EF Core + SQLite
  │ JWT 认证
  │ 内置：AI 代理 / 知识库 RAG / 文档提取(PdfPig+OpenXML) / Excel 导入(MiniExcel)
  ▼
服务器文件系统 (data/)
  ├── knowledge/*.md
  ├── inventory.xlsx
  └── flightlogs/*.tlog
```

### 二容器 Docker Compose

| 容器 | 镜像 | 端口 | 职责 |
|---|---|---|---|
| frontend | node:24-alpine | 3000 | Next.js SSR |
| backend | mcr.microsoft.com/dotnet/aspnet:10.0 | 8080 | ASP.NET Core API（含 AI 代理 / 解析器，2026-09 收编 Python ai-service） |
| wiki-nginx | nginx:alpine | 80/443(UDP+TCP) | 站点入口：TLS（Let's Encrypt IP 证书）、HTTP/3、反代 frontend、ArduPilot 中文镜像 |

---

## 二·五、权限与内容层（2026-11 新增）

### 权限矩阵

| 层 | 实现 |
|---|---|
| 定义 | `src/TeamPortal/Services/Permissions/PermissionCatalog.cs`：44 个权限点 + 4 组 + 默认矩阵 |
| 服务 | `PermissionService`：内存矩阵、`ReloadAsync`、`SaveAsync`（只落差异行）、`ResetRoleAsync`（删覆盖行） |
| 授权 | `Program.cs` 为每个权限点注册 `perm:<key>` 策略；端点用 `RequireAuthorization("perm:...")` 或 handler 内 `perms.Has(role, key)` |
| 管理 | `GET/PUT/DELETE /api/admin/permissions/{role}`（需 `admin.permissions.manage`；禁止收回自己的该权限） |
| 前端 | `PermissionsProvider.can()`；侧栏/按钮按权限过滤，未就绪时乐观放行避免闪烁 |

物料读路径统一走「查看库存 + 该等级」：列表、详情、扫码、流水、房间平面图、AI 实时库存、MCP 工具都读同一套判定；不满足时返回 404。

### 内容覆盖（界面文案 + 使用引导）

| 层 | 实现 |
|---|---|
| 数据表 | `SiteTexts`（key → value）、`GuideContents`（TourKey → StepsJson/Enabled/Version）、`UserTourProgresses`（UserId+TourKey 唯一） |
| 读取 | `GET /api/content/texts`（匿名 + default 限流）、`GET /api/content/guides`（登录） |
| 前端 | `ContentProvider`：未登录不请求 guides；`useCopy`、`useTourDefs` |
| 引导引擎 | `TourProvider` / `TourOverlay` / `TourBubble`：遮罩挖洞、跨页启动、无 target 的纯说明步骤居中展示 |
| 编辑 | `/admin/content`：位置优先展示、隐藏技术 key、只看已修改、步骤气泡卡片、预览播放 |

---

## 三、目录结构

```
team-portal/
├── web/                        # Next.js 前端
│   ├── app/
│   │   ├── layout.tsx          # 全局布局 + 导航
│   │   ├── page.tsx            # 仪表盘首页
│   │   ├── knowledge/          # 知识库 (MDX)
│   │   │   └── [...slug]/page.tsx
│   │   ├── inventory/          # 零件库存
│   │   │   └── page.tsx
│   │   └── flightlog/          # 飞行日志
│   │       └── page.tsx
│   ├── components/
│   │   ├── ui/                 # 原子组件
│   │   └── layout/             # 布局组件
│   └── lib/
│       └── api.ts              # 后端 API 类型定义
│
├── src/TeamPortal/             # ASP.NET Core 后端
│   ├── Program.cs              # 入口 (Minimal API)
│   ├── Endpoints/
│   │   ├── AuthEndpoints.cs    # POST /api/auth/register, /api/auth/login
│   │   ├── InventoryEndpoints.cs   # GET/POST /api/inventory
│   │   ├── KnowledgeEndpoints.cs   # GET /api/knowledge/*
│   │   └── FlightLogEndpoints.cs   # GET /api/flightlogs
│   ├── Services/
│   │   ├── InventoryService.cs     # MiniExcel 读 Excel
│   │   ├── KnowledgeService.cs     # 读本地 .md 文件
│   │   ├── FlightLogService.cs     # 飞行日志列表/下载/删除
│   │   ├── DocumentService.cs      # PDF/DOCX 提取 (PdfPig + OpenXML SDK)
│   │   └── AiProxyService.cs       # 直连 DeepSeek (聊天/搜索)
│   ├── Data/
│   │   ├── AppDbContext.cs         # EF Core SQLite
│   │   └── Models/                 # User, InventoryItem
│   └── TeamPortal.csproj
│
├── data/                       # 数据 (Git 忽略)
│   ├── knowledge/              # Markdown 知识库文件
│   ├── inventory.xlsx          # 零件索引表
│   └── flightlogs/             # .tlog 飞行日志
│
├── tests/
│   ├── api/                    # xUnit (C#)
│   └── web/                    # Vitest (前端)
│
├── docs/
│   ├── ARCHITECTURE.md         # 本文档
│   ├── ROADMAP.md              # 开发路线图
│   └── AGENT_GUIDE.md          # Agent 开发指南
│
├── docker-compose.yml
├── Makefile
├── .gitignore
├── .editorconfig
└── README.md
```

---

## 四、API 设计 (v1)

### 认证

```
POST /api/auth/register  { username, password, role }  → { token }
POST /api/auth/login     { username, password }        → { token }
```

### 知识库

```
GET  /api/knowledge/tree                               → ["队员手册.md", "CUADC规则.md", ...]
GET  /api/knowledge/content?path=队员手册.md             → "# 队员手册\n\n..."
```

### 学习库（/study）

按阶段组织的队内学习资料。**不新建内容区、不新建数据表**——内容就是知识库里约定目录的 Markdown，
因此搜索、备份、历史版本、AI 检索全部自动复用。

```
GET  /api/study/library                → { scopes: [{ scope, label, canEdit, overviewPath, stages:[...] }] }
GET  /api/knowledge/content?path=...   → 正文（与知识库同一个接口，同一套 ACL）
```

目录约定：

```
data/knowledge/公共/学习库/            ← 全员可读
├── _学习路径.md                       ← 总览（可选，页面默认展示）
├── 01-入门筑基/                       ← 一级子目录 = 阶段
│   ├── _阶段说明.md                   ← 阶段目标/时间预估/自检清单（可选）
│   ├── 01-认识航模.md                 ← 课时
│   └── 02-安全规范.md
└── 02-进阶实战/
data/knowledge/<部门>/学习库/          ← 仅该部门 + admin 可见
```

- 阶段/课时用**两位数字前缀**定序（`01`…`12`）；显示时前缀会被剥掉
- **下划线开头**的文件（`_学习路径` / `_阶段说明`）是说明，不当时课列出
- 阶段的子目录不当时课
- 阶段卡片上的「时长 / 目标」写在 `_阶段说明.md` 开头的**可选 front matter** 里：

  ```
  ---
  时长: 2-3 周
  目标: 认识航模与安全规范
  ---

  ## 阶段目标
  - 看懂机翼升力
  ```

  不写 front matter 就整篇当正文渲染；`---` 未闭合时按普通正文处理（绝不吃掉内容）。
  中文键（时长/目标）与英文键（duration/goal）都认。`_学习路径.md` 同理。
- 直接丢在 `学习库/` 根目录、没建阶段目录的 `.md` 会归到「**未分组**」阶段，不会凭空消失

页面两种模式：**学习路径总览**（编号阶段卡片 = 时长/目标/阶段说明/课时清单）与
**课时阅读**（面包屑 + 正文 + 右侧大纲 + 上一课/下一课）。课时标题的锚点 id 由
`MarkdownRenderer` 生成，规则与 `lib/studyNav.ts` 的 `slugify` 必须一致（有测试钉住）。

权限矩阵（与既有的 `KnowledgeAcl` **完全一致**，没有第二处权限实现）：

| 角色 | 公共/学习库 | 本部门/学习库 | 他部门/学习库 |
|---|---|---|---|
| 队员 | 只读 | 只读 | 不可见 |
| 部长 | 可编辑 | 可编辑 | 不可见 |
| admin | 可编辑 | 可编辑 | 可编辑 |

> ⚠️ 注意「部长可编辑公共」这一格：写接口挂在 `StaffOnly` 组，而 `KnowledgeAcl` 对 `公共/` 是直接放行的，
> 所以部长的真实可写范围本来就是「公共 + 本部门」——学习库只是如实反映，不做 UI 上的假限制。
> 删除仍限 admin。要收紧成「部长仅本部门」需要改全局知识库写权限，属于单独的一次 ACL 变更。

编辑入口：有权限时 /study 页面显示「编辑本库」，直接跳到既有的 `/admin/knowledge?path=...`（不重写编辑器）。

**学习进度（服务端，不是 localStorage）**

```
POST /api/study/progress   { path, completed }   本人勾选/取消（幂等）
GET  /api/study/stats?scope=飞训部                完成情况（部长/管理员）
```

- 表 `StudyProgresses`：`(UserId, Path)` 唯一 + 级联外键，一个用户一个课时只有一条记录
- 存服务端的原因：换设备不丢、清缓存不归零、用户改不了 —— 因此才能作为部门完成率与
  后续培训考核的依据。localStorage 版本做不出「完成情况」这个视图，因为那只存在于一个人浏览器里
- 勾选只允许**本人可见的真实课时**：用同一棵 ACL 过滤后的树校验，不另写一套判断
- 完成情况的范围语义：`公共` = 全队；部门名 = 该部门成员。权限为 admin 全部、
  部长仅「公共 + 本部门」，队员 403（`CanViewScopeStats`，有测试矩阵）

### 零件库存

```
GET  /api/inventory                                    → [{ id, name, category, qty, location, ... }]
POST /api/inventory                                    → 新增零件
PUT  /api/inventory/{id}                               → 更新数量
```

### 盘点 (Stocktake · /api/material)

流程与状态机：

```
发起(staff) → in_progress
   ├ pause ⇄ resume(暂停=成员停提,发起者可继续编辑)
   ├ cancel → cancelled(作废留痕,不改库存)
   └ delete → 硬删(任何未合并状态含作废可删)
全部项有实盘 → finalize → pending_merge(结果冻结)
复核       → merge   → completed(差异一次性写回库存,终态)
```

管理权：**发起者 + admin** 全权（编辑单行实盘/备注纠错、改派核查人[清空该行需重核]、增/删盘点项、暂停/恢复/取消/删除/两步合并）；其它部长只读；成员仅提交自己的任务（仅 in_progress，暂停即拒）。

关键端点：

```
POST   /api/material/stocktake/start  { type, grade }
POST   /api/material/stocktake/{id}/finalize          # 完成盘点(冻结结果)
POST   /api/material/stocktake/{id}/merge             # 合并入库(差异入账)
POST   /api/material/stocktake/{id}/pause|resume|cancel
DELETE /api/material/stocktake/{id}
POST   /api/material/stocktake/{id}/items  { inventoryItemId }        # 补项
DELETE /api/material/stocktake/{id}/items/{inventoryItemId}           # 移除项
POST   /api/material/stocktake/{id}/items/{inventoryItemId}/assign { userId }
PUT    /api/material/stocktake/{id}/item/{itemId} { actualQty, note } # 发起者纠错
POST   /api/material/stocktake/{id}/batch-check                        # 成员提交
GET    /api/material/stocktake/my-tasks                                # 我的任务
```

### 飞行日志

```
GET    /api/flightlogs                    → [{ filename, size, modified }]      // 列表
GET    /api/flightlogs/{filename}         → 二进制文件下载（Content-Disposition: attachment）
POST   /api/flightlogs/upload             → 上传 .tlog/.bin（本地 + 百度网盘同步）
DELETE /api/flightlogs/{filename}         → 删除（AdminOnly，硬删 + 审计）
GET/PUT /api/flightlogs/{filename}/meta   → 侧车元数据 JSON
```

### 固件下载（ArduPilot / PX4 代理）

前端在 `/flightlog` 的「固件下载」Tab 内。服务端只接受白名单路径段（source/vehicle/version/board/asset），
下载 URL 一律由上游目录数据推导并在目录中回查确认，因此不存在任意 URL/目录穿越面。

```
GET    /api/firmware/sources              → 来源列表（含 ArduPilot 机型白名单）
GET    /api/firmware/versions             → 版本目录（ArduPilot channels/历史版本、PX4 Release tag）
GET    /api/firmware/boards               → 飞控板目录（按 source/vehicle/version）
GET    /api/firmware/assets               → 该板子的可刷写镜像（apj/abin/hex/elf、px4）
GET    /api/firmware/download             → 代理下载（先落盘缓存 data/firmware 再发文件，支持 Range）
GET    /api/firmware/cache                → 缓存清单（StaffOnly）
DELETE /api/firmware/cache[/item]         → 清理缓存（AdminOnly，审计）
```

配置：`Firmware:CacheDir`（默认 `../../data/firmware`）、`Firmware:MaxBytes`（单文件上限，默认 64MB）、
`Firmware:CatalogTtlMinutes`（目录内存缓存 TTL，默认 30 分钟）、`Firmware:DownloadTimeoutSeconds`（默认 300）。

### Wiki 文档的存储位置与恢复

**文档存在哪**（`Knowledge:BasePath`，默认 `../../data/knowledge`，容器内即挂载的 `/data/knowledge`）：

```
宿主机   <部署目录>/data/knowledge/<目标文件夹>/<项目名>/<目录项路径>.md
容器内   /data/knowledge/<目标文件夹>/<项目名>/<目录项路径>.md
例       /opt/team-portal/data/knowledge/公共/wiki1/getting-started/installation.md
```

> 历史遗留：此前「翻译文档」功能会额外写一份 `<项目名>_EN/` 原文档。该功能已下线，
> 但已翻译项目留下的 `_EN/` 目录仍在，Wiki 详情页对这类历史任务仍可切「中 / EN」查看。

其他相关位置：

| 内容 | 位置 | 说明 |
|---|---|---|
| 覆盖写入的历史版本 | `data/knowledge/.history/<相同相对目录>/<文件名>.<yyyyMMdd-HHmmss>.bak` | `KnowledgeService.WriteFile` 每次覆盖前自动备份，**免费的恢复来源** |
| 源码工作区 | `<Wiki:WorkspaceRoot>/<taskId>/repo`（容器内默认 `/data/wiki-workspaces`，设置项可改） | 必须落在挂卷目录（`./data:/data`），否则重建容器会清空工作区、源码浏览全 404；路径记在 `WikiTask.WorkspacePath`，存在时补写文档会复用，不重新 clone/上传。只保留最近 `Wiki:WorkspaceKeep`（默认 20）个，丢失后可用「重新克隆」恢复 |
| 中英桥接 sidecar（历史遗留） | `data/knowledge/<原文路径>.zhidx.json`（英文文档旁） | 英文文档的中文摘要。**生成能力已于 task-13 整体移除**（英文文档太多，逐篇调 AI 太费 token）：没有定时任务、没有手动端点、没有开关，服务器不会再产生新的 sidecar。**只保留读取/索引路径**：已有的 sidecar 仍会被 `KnowledgeSearchService` 并入原文索引（已有文档的中英桥接依然有效），且仍是**内部衍生文件**（不进知识库树、不可被 content/download/MCP 读取） |
| 聊天建议问题 | `GET /api/ai/suggestions`（任意登录用户） | 空会话时下发的 4 条题，`kind ∈ doc`（文档真实 `##`/`###` 小节）/ `study`（`<部门>怎么学？`）/ `inventory`（真实房间/物料）。全部来自该用户有权访问的真实数据（文档题走 `KnowledgeService.GetTree` 的同一套 ACL），按 (role, dept, uid, 知识库路径) 缓存 10 分钟；库存物料少于 3 件时不出物料题；失败返回空数组 |
| 实时库存/货位注入 | `LiveInventoryContext` → `AiProxyService.ChatStream`（**不进索引**） | 聊天每次提问现查 `StorageLayout`/`InventoryItem`，把「[系统实时查询结果]」块注入上下文。**刻意不写进 RAG 索引**：数量随时在变而索引只在知识库文件变动时重建，写进去必然答过期数字。只在问题确实像在问库存/库位时才查，匹配要求完整物料名或编码（≥6 字符前缀），宁可少给也不给错；KB 空但有实时结果时不要求模型声明"未检索到队内资料" |
| 聊天的自主多轮检索（工具调用） | `AiProxyService.Agent.cs` + `KnowledgeToolSession`（只读） | 单次 top-k 分块检索答不了"整篇 45k 字的总结讲了什么"（只看得到 0.8%），于是给模型两个**只读**工具：`search_knowledge(query, top_k?)` 换词再检索、`read_document(path, offset?, length?)` 分页读正文（单页 ≤8000 字符）。工具轮 `stream:false` 带 tools，**最后一轮**才 `stream:true` 不带 tools → SSE 协议与前端不变。硬上限：`AI:MaxToolRounds`（默认 4，钳 1..8）轮 × 单轮 3 个调用、工具返回总量 ≤48000 字符（必须 ≥ 那份 45k 字总结，否则"用工具也读不完"）。ACL 复用 `KnowledgeService.GetTree` 的可见路径快照，`..`/绝对路径/盘符一律拒绝；每轮写 `RAG tools:` 统计日志（不记正文） |
| 任务与目录 JSON | SQLite `WikiTasks` 表（`CatalogJson` / `WorkspacePath` / `ErrorMessage`） | 目录决定"应该有哪些文档" |
| 标签导出模板 | SQLite `LabelTemplates` 表（`ElementsJson` 原样存元素数组） | task-17：**管理员维护、全队共用**的打印规范（冻结契约：`GET /api/label-templates` 任意登录可读，供导出；POST/PUT/DELETE/`{id}/default` 全部 AdminOnly）。服务端先校验后改库（尺寸 10..300、dpi ∈ {203,300,600}、元素 ≤50、越界/重复 id/字段白名单 7 个/字号 4..72/#RRGGBB 等），拒绝时不动已有模板；删掉默认模板会自动把最早的另一个提升为默认（保证"有模板就一定有默认"）。元素渲染与组合字段 `meta`（`${grade||"-"} 级 · ${locationCode||"库位未指定"} · ${category||"未分类"}`）的拼接都在前端 |
| 检索质量（查询侧，不动索引） | `KnowledgeSearchService.Query.cs` + `SearchSynonyms.cs` + 设置项 `AI:SearchSynonyms` | task-21：**只改查询侧**（不加中文单字索引、不改 CSR、不引 embedding）。① 疑问词只在查询**开头/结尾**剔除，过滤后凑不出 bigram 就退回原查询；② 同义词表（JSON，口语→文档用词，如「借」→「领用」、「仓库」→「库房」）命中键就把正式说法追加进查询（最多 6 个）；③ **弱结果自动二次检索**：判据是"没有任何有区分度的词命中"（df > max(20, 分块数/100) 算通用词），弱时用"去掉泛词 + 同义词"再查一遍并按文档取最高分合并去重；④ 弱结果在注入段明确警示模型「先换关键词再查」。`RAG search:` 行追加 `weak=/syn=/relax=`（原字段位置不变，RagStats 仍能解析） |
| 每日备份 | `/opt/backups/team-portal/*.tar.gz`（`deploy/backup.sh`） | 已排除 `firmware/`、`log-archive/` |

**文档缺失时怎么恢复**（诊断接口会告诉你缺哪些、能免费恢复哪些）：

```
GET  /api/wiki/tasks/{id}/diagnose               → 文档应存在的位置、缺失列表、可恢复列表、工作区是否还在
POST /api/wiki/tasks/{id}/restore-from-history   → 用 .history 历史版本恢复（零 AI 成本）
POST /api/wiki/tasks/{id}/retry-missing          → 只补齐缺失文档（复用目录与工作区，只对缺失项调用 AI）
```

三条恢复路径的成本与适用场景：

| 方式 | 成本 | 适用 |
|---|---|---|
| 从历史版本恢复 | **0** | 文档曾被覆盖/清空，但 `.history` 里还有旧版本 |
| 只补齐缺失文档 | 与「缺失篇数」成正比 | 文档从未写入成功（AI 没调用 write_doc）；已生成的不重跑、目录不重算、源码不重下 |
| 重新提交任务 | 整项目重跑 | 想换源/换目录结构时用（Wiki 导入页重新提交） |

> 生成完成后会校验文档是否真的落盘；一篇都没写出来会把任务标为失败（而不是静默"完成"），
> 部分缺失则在任务上留下告警文字。

### AI

```
POST /api/ai/chat     { question }                     → { answer } (SSE 流式，DeepSeek 直连)
POST /api/ai/search   { query }                       → [{ source, snippet, ... }]  (DeepSeek 直连)
```

### 管理 (Admin)

```
GET    /api/admin/stats                                → 系统统计
GET    /api/admin/users                                → 用户列表
POST   /api/admin/users        { username, password, role, departmentId }  # AdminOnly(部长用邀请码)
PUT    /api/admin/users/{id}   { role, departmentId, password }             # 部长可改本部门非admin(不可admin)
DELETE /api/admin/users/{id}                                                # AdminOnly
GET    /api/admin/departments                          → 部门列表
POST   /api/admin/departments  { name, description }                        # AdminOnly
PUT    /api/admin/departments/{id}                                          # AdminOnly
DELETE /api/admin/departments/{id}                                          # AdminOnly
POST   /api/admin/invite-codes { departmentId,maxUses,daysValid }           # staff;部长仅本部门或不限
GET    /api/admin/invite-codes                                              # admin 全部;部长仅自己的
POST   /api/admin/knowledge/write  { path, content }   → 写入文档
DELETE /api/admin/knowledge/delete?path=...             → 删除文档
POST   /api/admin/documents/upload (multipart/form-data) → 上传文档
GET    /api/admin/me                                   → 当前用户角色+部门
```

---

## 五、技术选型

| 层 | 选型 | 版本 |
|---|---|---|
| 前端框架 | Next.js (App Router) | 16+ |
| UI 组件 | Radix UI + Tailwind CSS | v4 |
| 图表 | recharts | ^3.7 |
| 流程图 | mermaid | ^11.12 |
| 代码高亮 | react-syntax-highlighter | ^16 |
| Markdown | react-markdown + remark-gfm | ^9 |
| C# 后端 | ASP.NET Core Minimal API | .NET 10 |
| ORM | Entity Framework Core | ^10 |
| 数据库 | SQLite | - |
| 认证 | JWT (Microsoft.AspNetCore.Authentication.JwtBearer) | - |
| Excel | MiniExcel (C#) | 1.46 |
| PDF 文本 | PdfPig (C#) | 0.1.16 |
| DOCX 文本 | DocumentFormat.OpenXml (C#) | 3.5 |
| AI SDK | DeepSeek API (C# 直连，SSE) | - |
| 部署 | Docker Compose | v3 |
| CI/CD | GitHub Actions | - |

---

## 六、与 OpenDeepWiki 的关系（已融合，2026-08-06 更新）

> **状态:OpenDeepWiki 的 Wiki 生成能力已完整融合进 Team Portal,不再独立部署/运行。**

```text
OpenDeepWiki(已停用)          Team Portal
┌──────────────────┐          ┌──────────────────┐
│ 代码→Wiki 生成     │  ──融合──▶ │ Wiki 文档模块      │
│ (git/zip)         │          │ /wiki + /wiki/import │
│                  │          │ WikiGeneratorService │
└──────────────────┘          │ (AI读源码生成文档)   │
                              │ git提交/ZIP上传      │
                              └──────────────────┘
```

融合情况:
- **WikiGeneratorService.cs**(`src/TeamPortal/Services/`)= 原 OpenDeepWiki 生成器移植版("Inspired by OpenDeepWiki WikiGenerator")
- 前端 Wiki 导入页(`web/app/(protected)/wiki/import/`)支持 git/ZIP 两种方式
- 生成的文档进入知识库(`data/knowledge/`),可被 AI RAG 检索
- **端口冲突说明**:OpenDeepWiki 原占 8080/3000,与 Team Portal 相同;因已融合,OpenDeepWiki 不再需要运行,冲突不存在

遗留事项:
- OpenDeepWiki 仓库 `G:\OpenDeepWiki` 保留作历史参考,不再部署
- `G:\长期资料库\CUADC技术资料库\` 等资料库内容可通过知识库上传/文档上传导入 Team Portal

---

## 七、部署架构

```
专用服务器 (Linux / Windows Server)
└── /opt/team-portal/
    ├── docker-compose.yml
    ├── data/              ← 数据卷 (定期备份)
    └── .env               ← 密钥 (不在 Git 中)

   Nginx (可选)
   └── team.yourdomain.com → localhost:3000
```
