"use client";

import { useEffect, useState } from "react";
import { api } from "@/lib/api";
import { displayName, type BatteryLoan } from "./batteryTypes";

function historyTime(value: string | null) {
  if (!value) return "—";
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? "时间未知" : date.toLocaleString("zh-CN", { hour12: false });
}

export function BatteryHistory({ refreshVersion = 0 }: { refreshVersion?: number }) {
  const [loans, setLoans] = useState<BatteryLoan[]>([]);
  const [activeOnly, setActiveOnly] = useState(false);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [retry, setRetry] = useState(0);

  useEffect(() => {
    let cancelled = false;
    api.get<BatteryLoan[]>(`/api/battery/loans?take=500&activeOnly=${activeOnly}`)
      .then(data => { if (!cancelled) setLoans(data); })
      .catch((e: unknown) => {
        if (!cancelled) setError(e instanceof Error ? e.message : "请稍后重试");
      })
      .finally(() => { if (!cancelled) setLoading(false); });
    return () => { cancelled = true; };
  }, [activeOnly, refreshVersion, retry]);

  // 刷新期间隐藏旧结果，避免将过期数据误认为当前查询结果。
  const [previousVersion, setPreviousVersion] = useState(refreshVersion);
  if (previousVersion !== refreshVersion) {
    setPreviousVersion(refreshVersion);
    setLoading(true);
    setError(null);
  }

  return (
    <section aria-label="借还历史" className="rounded-xl border border-border bg-surface p-6">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h2 className="font-medium">借还历史</h2>
        <label className="flex items-center gap-2 text-sm">
          <input type="checkbox" checked={activeOnly} onChange={e => {
            setActiveOnly(e.target.checked); setLoading(true); setError(null);
          }} />仅看未归还
        </label>
      </div>
      <p className="mt-2 text-xs text-muted">按借出时间倒序，最多显示最近 500 条{activeOnly ? "未归还" : ""}记录。时间按当前设备时区显示。</p>
      {loading ? <p role="status" className="py-6 text-sm text-muted">正在加载借还记录…</p>
        : error ? <div role="alert" className="py-6 text-sm text-danger">
          <p>借还记录加载失败：{error}</p>
          <button className="mt-3 rounded-lg border border-border px-3 py-2" onClick={() => {
            setLoading(true); setError(null); setRetry(v => v + 1);
          }}>重试</button>
        </div>
        : loans.length === 0 ? <p className="py-6 text-sm text-muted">{activeOnly ? "暂无未归还记录" : "暂无借还记录"}</p>
        : <>
          <p className="mt-2 text-xs text-muted">本次显示 {loans.length} 条{loans.length === 500 ? "，已达到显示上限，可能还有更早记录" : ""}。</p>
          {/* 表格保持可读列宽，手机端在容器内横向滚动。 */}
          <div className="mt-4 overflow-x-auto" tabIndex={0} role="region" aria-label="借还记录表格，可横向滚动">
            <table className="w-full min-w-[960px] text-left text-sm">
              <caption className="sr-only">借用人与归还人分别记录，学号缺失时显示未提供</caption>
              <thead className="border-b border-border text-muted"><tr>
                {["电池编号", "借用人", "借用人学号", "借出时间", "归还人", "归还人学号", "归还时间", "状态"].map(title => <th key={title} scope="col" className="whitespace-nowrap px-3 py-3 font-medium">{title}</th>)}
              </tr></thead>
              <tbody>{loans.map(loan => <tr key={loan.id} className="border-b border-border last:border-0">
                <td className="px-3 py-3 font-mono">{loan.battery?.code ?? `电池 #${loan.batteryId}`}</td>
                <td className="px-3 py-3">{displayName(loan.user) || `用户 #${loan.userId}`}{loan.authMethod === "idcode" && <span className="ml-2 text-xs text-muted" title="输学号免密认定">免密</span>}</td>
                <td className="px-3 py-3 font-mono">{loan.user?.studentId || "未提供"}</td>
                <td className="whitespace-nowrap px-3 py-3">{historyTime(loan.borrowedAt)}</td>
                <td className="px-3 py-3">{loan.returnedAt ? displayName(loan.returnedBy) || "未记录操作人" : "—"}</td>
                <td className="px-3 py-3 font-mono">{loan.returnedAt ? loan.returnedBy?.studentId || "未提供" : "—"}</td>
                <td className="whitespace-nowrap px-3 py-3">{historyTime(loan.returnedAt)}</td>
                <td className="whitespace-nowrap px-3 py-3">{loan.returnedAt ? "已归还" : "未归还"}</td>
              </tr>)}</tbody>
            </table>
          </div>
        </>}
    </section>
  );
}
