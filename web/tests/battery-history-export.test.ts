import { expect, it } from "vitest";
import { unzipSync, strFromU8 } from "fflate";
import { createHistoryWorkbook } from "@/components/battery/exportBatteryHistory";

it("生成真实 xlsx，保留学号前导零，并将公式样式内容存为文本", async () => {
  const blob = createHistoryWorkbook([["学号", "姓名"], ["001234", "=1+1"], ["004567", "小甲<&\u0001"]]);
  const buffer = await new Promise<ArrayBuffer>((resolve, reject) => {
    const reader = new FileReader();
    reader.onload = () => resolve(reader.result as ArrayBuffer);
    reader.onerror = reject;
    reader.readAsArrayBuffer(blob);
  });
  const files = unzipSync(new Uint8Array(buffer));
  const xml = strFromU8(files["xl/worksheets/sheet1.xml"]);
  expect(xml).toContain('t="inlineStr"');
  expect(xml).toContain("001234");
  expect(xml).toContain("=1+1");
  expect(xml).not.toContain("<f>");
  expect(xml).toContain("小甲&lt;&amp;");
  expect(xml).not.toContain("\u0001");
  expect(new DOMParser().parseFromString(xml, "application/xml").querySelector("parsererror")).toBeNull();
  expect(files["xl/workbook.xml"]).toBeDefined();
});
