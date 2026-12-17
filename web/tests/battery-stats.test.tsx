import "@testing-library/jest-dom/vitest";
import { render, screen, within, cleanup, fireEvent } from "@testing-library/react";
import { afterEach, expect, it, vi } from "vitest";
import { api } from "@/lib/api";
import { BatteryStats } from "@/components/battery/BatteryStats";

vi.mock("@/lib/api", () => ({ api: { get: vi.fn() } }));
afterEach(() => { cleanup(); vi.resetAllMocks(); });
const value = (label: string, count: string) => expect(within(screen.getByText(label).parentElement!).getByText(count)).toBeInTheDocument();

it("查询全队数据，维修退役不计入在库，逾期使用后台结果", async () => {
  vi.mocked(api.get).mockImplementation(async path => {
    if (path === "/api/battery") return [{status:"in_stock"}, {status:"borrowed"}, {status:"borrowed"}, {status:"repair"}, {status:"retired"}, {status:"charging"}];
    if (path === "/api/battery/overdue") return [{batteryId:2}];
    return [];
  });
  render(<BatteryStats />);
  await screen.findByText("2");
  value("在库（全队）", "1"); value("借出（全队）", "2");
  value("其中逾期未还", "1"); value("我在借", "0");
  expect(api.get).toHaveBeenCalledWith("/api/battery");
});

it("空数据仍显示零，失败显示错误并支持重试", async () => {
  vi.mocked(api.get).mockRejectedValue(new Error("网络断开"));
  render(<BatteryStats />);
  expect(await screen.findByRole("alert")).toHaveTextContent("网络断开");
  expect(screen.queryByText("0")).toBeNull();
  vi.mocked(api.get).mockResolvedValue([]);
  fireEvent.click(screen.getByText("重试统计"));
  expect(await screen.findAllByText("0")).toHaveLength(4);
});
