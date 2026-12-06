# 雏鹰之翼 · 航模队管理系统

高校航模队知识管理、零件库存、电池借还、飞行日志分析、设备接入、AI 助手平台。

## 功能模块

| 模块 | 功能 |
|---|---|
| 🏠 仪表盘 | 系统统计 + AI 对话面板 |
| 📚 知识库 | 公共/部门知识库，MDX 渲染，Mermaid 流程图，代码高亮 |
| 🎓 学习库 | 课程/文档学习进度、部门考核 |
| 📦 零件库存 | 库存列表、搜索筛选、低库存告警、**A/B/C 等级可见性**、库位布局、盘点、领用审批、报损、采购申请 |
| 🔋 电池借还 | 单件台账（每块唯一码）、扫码借出/归还、借还流水、超时提醒、标签批量直连打印 |
| 🏷️ 标签打印 | 物料/库位/电池二维码标签，模板设计器，**精臣 K3W 直连打印**（系统不再提供导出 PDF / 浏览器打印） |
| 📊 飞行日志 | 上传/下载/删除、固件下载、日志分析（WebTools） |
| 🤖 AI 助手 | DeepSeek API SSE 流式对话、RAG 知识库检索、实时库存问答（按等级过滤） |
| 🔌 设备接入 | ESP32/扫码终端：DeviceKey 认证、遥测上报、设备内用户登录后扫码借还；查物料需登录会话 |
| 🛡️ 事故安全 | 电池事故、飞行事故记录 |
| 📝 Wiki | 文档生成、编辑与版本管理 |
| 🧩 内容管理 | 界面文案（66 条）与使用引导（27 条）后台可编辑：位置优先、只看已修改、引导可预览 |
| ⚙️ 管理后台 | 用户/部门/资料/考核/邀请码/标签模板/日志/备份/设备/**权限矩阵（44 项）** |

## 技术栈

| 层 | 技术 |
|---|---|
| 前端 | Next.js 16 + Tailwind CSS 4 + Radix UI + recharts + react-qr-code |
| 后端 | ASP.NET Core 10 Minimal API + EF Core SQLite + JWT |
| AI/解析 | DeepSeek 直连 + MiniExcel + PdfPig + OpenXML SDK（全部 C# 内置） |
| 设备接入 | HTTP + `X-Device-Key`/`X-Device-Secret` + 设备内用户会话 |
| 标签打印 | 精臣 NIIMBOT K3W SDK（本机打印服务 WebSocket 桥接，`ws://127.0.0.1:37989`） |
| 部署 | Docker Compose + Nginx（wiki-nginx）+ GitHub Actions CI/CD + ghcr 镜像 |

## 角色与权限

系统使用**可配置权限矩阵**（44 个权限点，4 组：内容与知识 / 物料 / 团队 / 管理端）：

| 角色 | 默认权限数 | 说明 |
|---|---|---|
| 管理员 | 44 | 全部功能；可进「管理 → 权限管理」调整各角色权限 |
| 部长 | 35 | 成员基础 + 本部门管理、物料/电池管理、知识库编辑等 |
| 成员 | 18 | 查看知识库/库存（A/B/C 均默认可见）、自助借还电池、领用/盘点/采购申请 |

管理员在「权限管理」中的改动以覆盖值落库，只读接口与端点都按同一矩阵判定；点「恢复默认」即回到上表。
物料 A/B/C 等级：单价 ≥1000 为 A、100–999 为 B、<100 为 C；收回某等级权限后，列表、详情、扫码、AI 与设备端都无法读到该等级物料。

## 电池管理与扫码借还

1. 电池录进台账，每块生成唯一码（`BAT-0001`），用「打印标签」直连标签机打印后贴到电池上
2. 借出/归还：手机扫电池二维码，或柜边终端扫码（扫码枪/摄像头）；归还只能还自己借的（代还需 staff）
3. 借还流水自动记录借用人、时间；超时未还在台账高亮
4. 标签二维码内容为 `{baseUrl}/b/{code}`，扫码直接打开借还页

详见 [电池借还 API 与扫码接入](docs/电池借还API.md)。

## 设备接入（ESP32 / 扫码终端）

- 管理端「管理 → 设备管理」创建设备，一次性拿到 `DeviceKey` / `Secret`
- 设备用 `X-Device-Key` / `X-Device-Secret` 认证，可上报遥测（重量/温度/门磁等）
- 设备终端页 `/device` 免网页登录：配置设备凭据 → 使用人在设备上登录 → 扫码借还
- 扫码查物料库位必须已登录设备内用户会话，并按该用户的权限与物料等级过滤

详见 [设备接入 API](docs/设备接入API.md)。

## 快速开始

```bash
# 本地开发
make dev

# 运行测试
make test

# 构建
make build
```

## 文档

- [API 参考](docs/API.md)（认证、模块索引、全部接口清单）
- [架构设计](docs/ARCHITECTURE.md)
- [使用指南](docs/使用指南.md)（给队员/部长/管理员，含常见问题）
- [权限管理设计](docs/权限管理设计.md)（44 个权限点、默认矩阵、端点覆盖）
- [内容管理设计](docs/内容管理设计.md)（界面文案与使用引导的编辑方式）
- [引导编写指南](docs/引导编写指南.md)（给 Agent：新增/修改使用引导的 SOP 与验收清单）
- [物料管理规范](docs/物料管理规范.md)（分级/库位/领用归还/盘点/报损/采购执行标准）
- [设备接入 API](docs/设备接入API.md)（ESP32 遥测、设备内用户登录）
- [电池借还 API](docs/电池借还API.md)（台账、借还、扫码接入、标签打印）
- [标签打印 SDK 接入](docs/标签打印SDK接入.md)（精臣 K3W，仅直连打印）
- [推广文案](docs/推广文案.md)（可直接复制发群）
- [开发路线图](docs/ROADMAP.md)
- [Agent 开发指南](docs/AGENT_GUIDE.md)

## 目录结构

```
team-portal/
├── web/            # Next.js 前端
├── src/TeamPortal/ # ASP.NET Core 后端
├── deploy/         # 部署脚本与 Nginx 配置
├── data/           # 数据文件 (Git 忽略)
├── tests/          # 测试 (xUnit + Vitest + Playwright)
└── docs/           # 文档
```

## 开发约束

- 禁止直接推 main 分支，走 `feat/*` / `fix/*` / `docs/*` 分支 + PR
- 提交前必须 `make test` 通过（Windows 用四条门禁：dotnet test / tsc / vitest / playwright）
- 新功能必须有测试
- 详见 [Agent 开发指南](docs/AGENT_GUIDE.md)

## 生产部署

生产服务器：`8.137.161.160`（admin 用户，1.8G 内存，**服务器上禁止任何构建**）。

### 镜像部署（当前生产实际方式）

CI 在 main 全绿后构建并推送 ghcr 镜像（tag = `sha-<完整40位commit>`），服务器只拉镜像、不构建：

```bash
cd ~/teamportal
export TEAMPORTAL_IMAGE_TAG=sha-<完整40位sha>
sudo -E docker compose -f docker-compose.yml -f docker-compose.ghcr.yml -f docker-compose.limits.yml pull
sudo -E docker compose -f docker-compose.yml -f docker-compose.ghcr.yml -f docker-compose.limits.yml up -d --no-build
```

> ⚠️ 服务器工作区的 `deploy/deploy.sh` / `docker-compose.yml` 有本地改动，直接跑 `deploy.sh` 会在第一步 `git pull` 报冲突；部署前先确认或先把本地改动整理回仓库。
> 自动部署 watcher（`deploy/auto-deploy.sh`）需要 root cron 才会运行；当前未安装时按上面的手动命令部署。

### HTTPS 证书

生产使用 Let's Encrypt **IP 证书**（shortlived，约 6 天），由 root cron 每 6 小时检查续期并 reload nginx（`docker run certbot/certbot renew --webroot`）；续期日志在 `deploy/certbot-renew.log`。

### 数据备份

应用内每 6 小时自动备份 SQLite 到 `data/backups/db/`（含完整性校验与启动自恢复）；部署前也会自动备份一次。

## License

MIT
