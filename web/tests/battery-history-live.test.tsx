import "@testing-library/jest-dom/vitest";
import { render, screen, fireEvent, waitFor, cleanup } from "@testing-library/react";
import { afterEach, expect, it, vi } from "vitest";
import { BatteryHistory } from "@/components/battery/BatteryHistory";
import { api } from "@/lib/api";

vi.mock("@/lib/api", () => ({ api: { get: vi.fn() } }));
afterEach(() => { cleanup(); vi.resetAllMocks(); });

it("展示接口记录中的双方身份，保留学号前导零，并向后台筛选未归还", async () => {
  vi.mocked(api.get).mockResolvedValueOnce([{
    id: 1, batteryId: 1, battery: { code: "BAT-01" }, userId: 1,
    user: { username: "borrower", displayName: "小甲", studentId: "00123" },
    returnedBy: { username: "returner", displayName: "小乙", studentId: "00456" },
    borrowedAt: "2026-12-01T08:00:00Z", returnedAt: "2026-12-02T08:00:00Z",
  }]).mockResolvedValueOnce([]);
  render(<BatteryHistory />);
  expect(await screen.findByText("小甲")).toBeInTheDocument();
  expect(screen.getByText("小乙")).toBeInTheDocument();
  expect(screen.getByText("00123")).toBeInTheDocument();
  expect(screen.getByText("00456")).toBeInTheDocument();
  fireEvent.click(screen.getByLabelText("仅看未归还"));
  expect(await screen.findByText("暂无未归还记录")).toBeInTheDocument();
  expect(api.get).toHaveBeenLastCalledWith("/api/battery/loans?take=500&activeOnly=true");
});

it("失败时显示重试，不将错误当成空记录", async () => {
  vi.mocked(api.get).mockRejectedValueOnce(new Error("网络断开")).mockResolvedValueOnce([]);
  render(<BatteryHistory />);
  expect(await screen.findByRole("alert")).toHaveTextContent("网络断开");
  expect(screen.queryByText("暂无借还记录")).not.toBeInTheDocument();
  fireEvent.click(screen.getByText("重试"));
  await waitFor(() => expect(screen.getByText("暂无借还记录")).toBeInTheDocument());
});
