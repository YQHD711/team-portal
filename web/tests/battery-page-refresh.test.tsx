import "@testing-library/jest-dom/vitest";
import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, expect, it, vi } from "vitest";
import BatteriesPage from "@/app/(protected)/batteries/page";
import { api } from "@/lib/api";

vi.mock("@/lib/api", () => ({ api: { get: vi.fn(), post: vi.fn() } }));
vi.mock("@/lib/hooks", () => ({ useCurrentUser: () => ({ user: { role: "admin" } }) }));
vi.mock("@/components/battery/BatteryLabelExportButton", () => ({ BatteryLabelExportButton: () => null }));
vi.mock("@/components/battery/BatteryCreateForm", () => ({ BatteryCreateForm: ({ onSubmit }: { onSubmit: (form: object) => void }) => <button onClick={() => onSubmit({code:"TEST", model:"", health:"正常", notes:"", count:1})}>确认新增</button> }));
afterEach(() => { cleanup(); vi.resetAllMocks(); });

const summaryPaths = ["/api/battery", "/api/battery/mine", "/api/battery/overdue", "/api/battery/loans?take=500&activeOnly=false"];
function expectSummaryRequests(count: number) {
  for (const path of summaryPaths) expect(vi.mocked(api.get).mock.calls.filter(([url]) => url === path)).toHaveLength(count);
}

it("首次仅加载一次，搜索、回车和状态筛选不重拉统计历史，刷新仍更新全部", async () => {
  vi.mocked(api.get).mockResolvedValue([]);
  render(<BatteriesPage />);
  await screen.findByText("暂无借还记录");
  expectSummaryRequests(1);
  const search = screen.getByPlaceholderText("搜编码或型号，回车查询");
  const initialCalls = vi.mocked(api.get).mock.calls.length;
  for (const text of ["B", "BA", "BAT"]) {
    fireEvent.change(search, { target: { value: text } });
    expect(api.get).toHaveBeenCalledTimes(initialCalls);
  }
  fireEvent.keyDown(search, { key: "Enter", isComposing: true });
  expect(api.get).toHaveBeenCalledTimes(initialCalls);
  fireEvent.keyDown(search, { key: "Enter" });
  await waitFor(() => expect(api.get).toHaveBeenCalledWith("/api/battery?search=BAT"));
  expect(api.get).toHaveBeenCalledTimes(initialCalls + 1);
  fireEvent.keyDown(search, { key: "Enter" });
  expect(api.get).toHaveBeenCalledTimes(initialCalls + 2);
  fireEvent.change(search, { target: { value: "尚未提交" } });
  fireEvent.change(screen.getByRole("combobox"), { target: { value: "repair" } });
  await waitFor(() => expect(api.get).toHaveBeenCalledWith("/api/battery?status=repair&search=BAT"));
  expectSummaryRequests(1);
  fireEvent.change(search, { target: { value: "" } });
  fireEvent.keyDown(search, { key: "Enter" });
  await waitFor(() => expect(api.get).toHaveBeenCalledWith("/api/battery?status=repair"));
  fireEvent.click(screen.getByText("刷新"));
  await waitFor(() => expectSummaryRequests(2));
});

it.each(["借出", "归还", "新增"])("%s成功后更新统计和历史", async action => {
  vi.mocked(api.get).mockImplementation(async url => url.startsWith("/api/battery?") ? [{id:1, code:"TEST", status:action === "归还" ? "borrowed" : "in_stock"}] : []);
  vi.mocked(api.post).mockResolvedValue({});
  render(<BatteriesPage />);
  await screen.findByText("TEST");
  expectSummaryRequests(1);
  if (action === "新增") {
    fireEvent.click(screen.getByText("新增电池"));
    fireEvent.click(screen.getByText("确认新增"));
  } else fireEvent.click(screen.getByRole("button", { name: action }));
  await waitFor(() => expectSummaryRequests(2));
  expect(api.post).toHaveBeenCalledTimes(1);
});
