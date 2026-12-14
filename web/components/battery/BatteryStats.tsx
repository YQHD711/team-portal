"use client";

import { useEffect, useState } from "react";
import { api } from "@/lib/api";
import type { BatteryItem, BatteryLoan } from "./batteryTypes";

interface Counts { inStock: number; borrowed: number; overdue: number; mine: number }

/** 全队统计独立查询，不使用页面经过搜索或筛选后的电池列表。 */
export function BatteryStats() {
  const [counts, setCounts] = useState<Counts | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [retry, setRetry] = useState(0);

  useEffect(() => {
    let cancelled = false;
    Promise.all([
      api.get<BatteryItem[]>("/api/battery"),
      api.get<BatteryLoan[]>("/api/battery/overdue"),
      api.get<BatteryLoan[]>("/api/battery/mine"),
    ]).then(([items, overdue, mine]) => {
      if (!cancelled) setCounts({
        inStock: items.filter(item => item.status === "in_stock").length,
        borrowed: items.filter(item => item.status === "borrowed").length,
        overdue: new Set(overdue.map(loan => loan.batteryId)).size,
        mine: new Set(mine.map(loan => loan.batteryId)).size,
      });
    }).catch((e: unknown) => {
      if (!cancelled) setError(e instanceof Error ? e.message : "请稍后重试");
    });
    return () => { cancelled = true; };
  }, [retry]);

  return <section aria-label="电池统计" className="space-y-2">
    {error ? <div role="alert" className="rounded-xl border border-danger/40 bg-danger/5 p-4 text-sm">
      <p>统计加载失败：{error}</p>
      <button className="mt-2 rounded-lg border border-border px-3 py-2" onClick={() => {
        setError(null); setCounts(null); setRetry(v => v + 1);
      }}>重试统计</button>
    </div> : <>
      {/* 小屏两列、桌面四列，保留原有“我在借”并补全全队统计。 */}
      <div className="grid grid-cols-2 gap-3 lg:grid-cols-4" aria-busy={!counts}>
        {[
          { label: "在库（全队）", value: counts?.inStock },
          { label: "借出（全队）", value: counts?.borrowed },
          { label: "其中逾期未还", value: counts?.overdue },
          { label: "我在借", value: counts?.mine },
        ].map(({ label, value }) => <div key={label} className="rounded-xl border border-border bg-surface p-4">
          <h2 className="text-xs font-medium text-faint">{label}</h2>
          <p className={`mt-1 text-2xl font-bold ${label === "其中逾期未还" && (value ?? 0) > 0 ? "text-danger" : ""}`}>{value ?? "—"}</p>
        </div>)}
      </div>
      {!counts && <p role="status" className="text-xs text-muted">正在加载统计…</p>}
    </>}
    <p className="text-xs text-muted">全队数量不受下方搜索、筛选影响。在库仅统计“在库”状态，不含充电、维修和退役。逾期按后台规则判断。</p>
  </section>;
}
