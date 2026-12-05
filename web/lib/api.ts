/** API client for Team Portal backend. All HTTP requests go through here. */

import { API_BASE, isBrowser } from "./api-base";
import { isOnLoginPage } from "./auth";
import { downloadWithProgress, type DownloadOptions, type DownloadProgress } from "./api-download";

export type { DownloadOptions, DownloadProgress };

const DEFAULT_TIMEOUT = 30000; // 30 seconds
const UPLOAD_TIMEOUT = 1800000; // 30 minutes — 大文件上传(最高1GB)+ Next.js rewrites 转发
// AI 流式的「等首字节」超时单独一档：聊天会先跑工具检索轮，用 30s 会把正常请求误杀。
// 首字节到达后不再限总时长（长回答本来就要几十秒），空闲超时由 ai-stream 的 consumeAiStream 负责。
const STREAM_FIRST_BYTE_TIMEOUT = 120000;

type RequestOptions = RequestInit & {
  /** Override request timeout in milliseconds */
  timeoutMs?: number;
};

async function request<T>(
  endpoint: string,
  options: RequestOptions = {}
): Promise<T> {
  const { timeoutMs = DEFAULT_TIMEOUT, ...fetchOptions } = options;
  const token = isBrowser() ? localStorage.getItem("token") : null;
  const controller = new AbortController();
  const timeoutId = setTimeout(() => controller.abort(), timeoutMs);

  const isFormData = fetchOptions.body instanceof FormData;
  const headers: HeadersInit = {
    ...(isFormData ? {} : { "Content-Type": "application/json" }),
    ...(token ? { Authorization: `Bearer ${token}` } : {}),
    ...fetchOptions.headers,
  };

  try {
    const res = await fetch(`${API_BASE}${endpoint}`, {
      ...fetchOptions,
      headers,
      signal: controller.signal,
    });

    clearTimeout(timeoutId);

    // Auto-redirect on 401（登录页上不跳，否则会自刷新成死循环）
    if (res.status === 401 && isBrowser()) {
      localStorage.removeItem("token");
      if (!isOnLoginPage()) window.location.href = "/auth/login";
      throw new Error("登录已过期，请重新登录");
    }

    if (!res.ok) {
      const error = await res.json().catch(() => ({
        detail: `请求失败 (${res.status})`,
      }));
      throw new Error(error.detail || `HTTP ${res.status}`);
    }

    const text = await res.text();
    return text ? JSON.parse(text) : ({} as T);
  } catch (err) {
    clearTimeout(timeoutId);
    if (err instanceof DOMException && err.name === "AbortError") {
      throw new Error("请求超时，请检查网络连接");
    }
    throw err;
  }
}

export const api = {
  get: <T>(endpoint: string, timeoutMs?: number) =>
    request<T>(endpoint, { timeoutMs }),
  post: <T>(endpoint: string, body: unknown, timeoutMs?: number) =>
    request<T>(endpoint, {
      method: "POST",
      body: body instanceof FormData ? body : JSON.stringify(body),
      // multipart 上传默认给 3 分钟,避免大文件超过 30s 默认超时
      timeoutMs: timeoutMs ?? (body instanceof FormData ? UPLOAD_TIMEOUT : DEFAULT_TIMEOUT),
    }),
  put: <T>(endpoint: string, body: unknown, timeoutMs?: number) =>
    request<T>(endpoint, {
      method: "PUT",
      body: body instanceof FormData ? body : JSON.stringify(body),
      timeoutMs: timeoutMs ?? (body instanceof FormData ? UPLOAD_TIMEOUT : DEFAULT_TIMEOUT),
    }),
  delete: <T>(endpoint: string, timeoutMs?: number) =>
    request<T>(endpoint, { method: "DELETE", timeoutMs }),
  /**
   * 带鉴权的流式下载：逐块读响应体并回调进度，最后拼成 Blob 由调用方另存（见 lib/download.ts）。
   * <a href> 发不出 Authorization 头，而 JWT 存在 localStorage，所以下载必须走 fetch。
   * 实现放在 lib/api-download.ts（本文件已接近 200 行上限）。
   */
  download: (endpoint: string, options: DownloadOptions = {}): Promise<Blob> =>
    downloadWithProgress(endpoint, options),
  /**
   * SSE/流式请求：返回原生 Response，由调用方解析流。
   * 注意：timeoutMs 只约束「拿到响应头」这一段，拿到后立即清除定时器 ——
   * 否则 30s 后 abort() 会在读 body 中途掐断长回答（AI 流式回答就是这么被截断的）。
   * 长流的超时控制应由调用方按「读空闲」自行处理。
   *
   * signal：调用方取消（如页面的「停止」按钮）时中止流；中止会以「已取消」错误抛出，
   * 与「请求超时」区分开，前端才能给出不同提示。
   */
  stream: async (endpoint: string, body: unknown, timeoutMs?: number, signal?: AbortSignal): Promise<Response> => {
    const controller = new AbortController();
    const timeoutId = setTimeout(() => controller.abort(), timeoutMs ?? STREAM_FIRST_BYTE_TIMEOUT);
    const onOuterAbort = () => controller.abort();
    if (signal) {
      if (signal.aborted) controller.abort();
      else signal.addEventListener("abort", onOuterAbort, { once: true });
    }
    const token = isBrowser() ? localStorage.getItem("token") : null;
    try {
      const res = await fetch(`${API_BASE}${endpoint}`, {
        method: "POST",
        headers: {
          "Content-Type": "application/json",
          ...(token ? { Authorization: `Bearer ${token}` } : {}),
        },
        body: JSON.stringify(body),
        signal: controller.signal,
      });
      clearTimeout(timeoutId);
      if (res.status === 401 && isBrowser()) {
        localStorage.removeItem("token");
        if (!isOnLoginPage()) window.location.href = "/auth/login";
        throw new Error("登录已过期，请重新登录");
      }
      if (!res.ok) {
        // 带上 status：调用方用 ai-stream.toAiStreamError 才能区分 401/429/503，
        // 而不是把所有失败都显示成「AI 服务暂不可用」。
        const httpErr = new Error(`HTTP ${res.status}`) as Error & { status?: number };
        httpErr.status = res.status;
        throw httpErr;
      }
      return res;
    } catch (err) {
      clearTimeout(timeoutId);
      if (signal?.aborted) throw new Error("已取消");
      if (err instanceof DOMException && err.name === "AbortError") {
        throw new Error("请求超时，请检查网络连接");
      }
      throw err;
    } finally {
      signal?.removeEventListener("abort", onOuterAbort);
    }
  },
};
