# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## 项目概述

高校航模队管理与运营系统，覆盖知识库、零件库存（A/B/C 分级）、电池借还、飞行日志分析、AI 助手、设备接入、内容管理（界面文案 + 引导）与可配置权限矩阵。Docker Compose 部署（frontend / backend / wiki-nginx 三容器，2026-09 收编 Python ai-service），ghcr 镜像 + GitHub Actions CI/CD。

## 当前状态

项目已完成 Phase 0-9 并持续迭代，**所有核心模块均已实现并运行**（main = `4410675`，2026-12-06）：

- ✅ 后端：ASP.NET Core 10 Minimal API（`src/TeamPortal/`）
- ✅ 前端：Next.js 16 App Router（`web/`）
- ✅ AI：DeepSeek 直连 + 解析器内置 C#（MiniExcel / PdfPig / OpenXML SDK）
- ✅ 数据库：SQLite（EF Core Migrations，2026-08 起；历史库见 `deploy/ef-baseline.sql`）
- ✅ 权限矩阵：44 个权限点、默认 member 18 / 部长 35 / admin 44，管理端可调（`Services/Permissions/`）
- ✅ 内容管理：界面文案 66 条 + 使用引导 27 条，后台可编辑、可预览（`web/lib/copy`、`web/lib/tours`）
- ✅ 物料 A/B/C 分级可见（单价 ≥1000/100–999/<100），读路径统一授权
- ✅ 标签打印：精臣 K3W 直连（**系统不提供导出 PDF / 浏览器打印**）
- ✅ `Makefile` / `docker-compose.yml` / `.github/workflows/ci.yml`

**运行方式**：
```bash
dotnet run --project src/TeamPortal/    # 后端 :8080
cd web && npm run dev                   # 前端 :3000
```

**管理员**：首次部署由 `.env` 的 `ADMIN__PASSWORD` 注入初始口令，首次登录必须改密；口令不得写入文档、脚本或聊天记录。
- ✅ `docs/ARCHITECTURE.md` — 架构权威来源
- ✅ `docs/ROADMAP.md` — 开发路线图（Phase 0 → Phase 6）
- ✅ `docs/AGENT_GUIDE.md` — Agent 工作方式与约束

收到开发任务时，先检查对应源代码是否已存在；若仍在设计阶段，按 `docs/ROADMAP.md` 从 Phase 0 开始搭建。

## 常用命令（Phase 0 实现后生效）

```bash
make build    # 编译 (C# + Next.js)
make test     # 全量测试 (xUnit + Vitest)
make dev      # 本地开发启动 (docker compose up)
make lint     # 代码风格检查
make clean    # 清理构建产物
```

单独测试：
```bash
dotnet test tests/api/          # C# xUnit（约 1070 passed，Windows 需把 TMP/TEMP 指到工作区内）
cd web && npx tsc --noEmit      # 类型
cd web && npx vitest run        # 前端 Vitest（约 900 passed）
cd web && npx playwright test   # E2E（约 76 passed）
```

## 架构

```
浏览器 → Next.js (:3000) → ASP.NET Core (:8080) → SQLite
                                   │
                                   ├── 直读 data/knowledge/*.md
                                   ├── DeepSeek API（直连，聊天/搜索/系统Agent/Wiki生成）
                                   ├── JWT 认证 + TokenVersion 撤销
                                   ├── 权限矩阵（44 点，perm:<key> 策略）
                                   └── 内容覆盖（SiteTexts / GuideContents，未覆盖回落代码默认）
```

- **前端** (`web/`): Next.js 16 App Router + Tailwind CSS 4 + Radix UI + recharts + mermaid + react-markdown
- **后端** (`src/TeamPortal/`): ASP.NET Core 10 Minimal API + EF Core SQLite + JWT；内置 AI 代理（DeepSeek）、知识库 RAG、文档提取（PdfPig/OpenXML）、Excel 导入（MiniExcel）
- **数据** (`data/`): 知识库 .md 文件、`inventory.xlsx`、飞行日志 `.tlog`，整个目录 Git 忽略，运行时挂载。Agent 测试时手动往 `data/knowledge/` 放 `.md` 文件即可验证知识库功能

## 部署与运维要点

- CI：`.github/workflows/ci.yml`（test-csharp / test-web / lint / e2e，main 额外 build-push ghcr）
- 生产：阿里云 `8.137.161.160`（1.8G 内存，**服务器上禁止任何构建**）；镜像 tag = `sha-<完整40位commit>`
- 当前服务器：自动部署 cron 未安装，更新走手动 pull 镜像 + compose up（见 `deploy/README.md`）；`deploy.sh` 的 `git pull` 会因服务器本地改动失败
- TLS：Let's Encrypt IP 证书（约 6 天有效），root cron 每 6 小时 `certbot renew --webroot` + reload `wiki-nginx`
- 数据备份：应用内每 6 小时自动备份到 `data/backups/db/`

## 代码规范要点

- **代码风格统一遵循 `.editorconfig`**：C# 4 空格缩进，TS/JSON/YAML/MD 2 空格缩进，Makefile Tab 缩进
- C#: Minimal API（不用传统 Controller），一个 Endpoint 一个文件，Services 纯逻辑不依赖 HTTP 上下文；错误处理统一 `try-catch → Problem()` 返回标准错误 JSON
- TypeScript: 禁用 `any`，API 调用统一走 `lib/api.ts` 封装，不直接 fetch
- 单文件不超过 200 行
- 不硬编码路径/密钥，用配置文件或环境变量注入

## 测试要求

| 端 | 框架 | 目录 | 覆盖要求 |
|---|---|---|---|
| C# | xUnit | tests/api/ | Services **必须**测（单元），Endpoints **建议**测（集成） |
| 前端 | Vitest | web/tests/ | 关键交互**必须**测 |

## Git 工作流

```
main（禁止直推）← phase/N-name ← task/N.M-name（Agent 开发分支）
                         └── fix/xxx
```

- Commit 格式: `feat(scope): description` / `fix(scope): description`
- 提交前必须 `make test` 通过
- CI 通过才合并

## 禁止事项

| 禁止 | 原因 |
|---|---|
| 直接在 main 分支改代码 | 必须走 PR + CI |
| 跳过测试 | CI 会挡，浪费时间 |
| 在 OpenDeepWiki 仓库里加代码 | 两个产品独立 |
| 引入新语言/框架 | 保持技术栈统一 |
| 硬编码路径/密钥 | 用配置注入 |
| 单文件超过 200 行 | 不可维护 |
| TypeScript `any` 类型 | 类型安全底线 |
