import "@testing-library/jest-dom/vitest";
import { render, screen, fireEvent, waitFor, cleanup } from "@testing-library/react";
import { afterEach, expect, it, vi } from "vitest";
import { BatteryHistory } from "@/components/battery/BatteryHistory";
import { api } from "@/lib/api";
import { saveBlob } from "@/lib/download";

vi.mock("@/lib/api", () => ({ api: { get: vi.fn() } }));
vi.mock("@/lib/download", () => ({ saveBlob: vi.fn(), datedFilename: (prefix: string) => prefix + ".xlsx" }));
afterEach(() => { cleanup(); vi.resetAllMocks(); });

it("普通成员不显示双方学号列和导出按钮，仍可查看姓名与状态", async () => {
  vi.mocked(api.get).mockResolvedValue([{
    id: 1, batteryId: 1, userId: 1,
    user: { username: "borrower", displayName: "小甲", studentId: "00123" },
    returnedBy: { username: "returner", displayName: "小乙", studentId: "00456" },
    borrowedAt: "2026-12-01T08:00:00Z", returnedAt: "2026-12-02T08:00:00Z",
  }]);
  render(<BatteryHistory />);
  expect(await screen.findByText("小甲")).toBeInTheDocument();
  expect(screen.getByText("小乙")).toBeInTheDocument();
  expect(screen.getByText("已归还")).toBeInTheDocument();
  expect(screen.queryByText("00123")).toBeNull();
  expect(screen.queryByText("00456")).toBeNull();
  expect(screen.queryByRole("columnheader", { name: "借用人学号" })).toBeNull();
  expect(screen.queryByRole("columnheader", { name: "归还人学号" })).toBeNull();
  expect(screen.queryByRole("button", { name: /导出/ })).toBeNull();
});

it("展示接口记录中的双方身份，保留学号前导零，并向后台筛选未归还", async () => {
  vi.mocked(api.get).mockResolvedValueOnce([{
    id: 1, batteryId: 1, battery: { code: "BAT-01" }, userId: 1,
    user: { username: "borrower", displayName: "小甲", studentId: "00123" },
    returnedBy: { username: "returner", displayName: "小乙", studentId: "00456" },
    borrowedAt: "2026-12-01T08:00:00Z", returnedAt: "2026-12-02T08:00:00Z",
  }]).mockResolvedValueOnce([]);
  render(<BatteryHistory canViewStudentIds />);
  expect(await screen.findByText("小甲")).toBeInTheDocument();
  expect(screen.getByText("小乙")).toBeInTheDocument();
  expect(screen.getByText("00123")).toBeInTheDocument();
  expect(screen.getByText("00456")).toBeInTheDocument();
  fireEvent.click(screen.getByLabelText("仅看未归还"));
  expect(await screen.findByText("暂无未归还记录")).toBeInTheDocument();
  expect(api.get).toHaveBeenLastCalledWith("/api/battery/loans?take=500&activeOnly=true");
});

it("导出按钮在无数据时禁用，筛选后导出对应记录数", async () => {
  const loan = { id: 1, batteryId: 1, userId: 1, borrowedAt: "2026-12-01T08:00:00Z", returnedAt: null };
  vi.mocked(api.get).mockResolvedValueOnce([loan, { ...loan, id: 2 }]).mockResolvedValueOnce([loan]);
  render(<BatteryHistory canExport />);
  const button = screen.getByRole("button", { name: "导出当前记录（Excel）" });
  expect(button).toBeDisabled();
  await waitFor(() => expect(button).toBeEnabled());
  fireEvent.click(button);
  expect(saveBlob).toHaveBeenLastCalledWith(expect.any(Blob), "电池借还-当前记录-2条.xlsx");
  fireEvent.click(screen.getByLabelText("仅看未归还"));
  expect(button).toBeDisabled();
  await waitFor(() => expect(button).toBeEnabled());
  fireEvent.click(button);
  expect(saveBlob).toHaveBeenLastCalledWith(expect.any(Blob), "电池借还-未归还-1条.xlsx");
});

it("失败时显示重试，不将错误当成空记录", async () => {
  vi.mocked(api.get).mockRejectedValueOnce(new Error("网络断开")).mockResolvedValueOnce([]);
  render(<BatteryHistory />);
  expect(await screen.findByRole("alert")).toHaveTextContent("网络断开");
  expect(screen.queryByText("暂无借还记录")).not.toBeInTheDocument();
  fireEvent.click(screen.getByText("重试"));
  await waitFor(() => expect(screen.getByText("暂无借还记录")).toBeInTheDocument());
});
