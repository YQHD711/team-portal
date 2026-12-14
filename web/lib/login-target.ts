/**
 * 登录成功后该去哪：优先 AuthGuard 带过来的 `?next=`，否则首页。
 *
 * `next` 来自 URL（用户可控），所以必须**只接受站内路径**：
 * 以 `/` 开头且不是 `//`（`//evil.com` 是协议相对地址，会被浏览器当成外站 → 开放重定向）。
 */
export function loginTarget(): string {
  if (typeof window === "undefined") return "/";
  const raw = new URLSearchParams(window.location.search).get("next");
  if (!raw || !raw.startsWith("/") || raw.startsWith("//")) return "/";
  return raw;
}

