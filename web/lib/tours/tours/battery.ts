import { ALL_ROLES, type TourDef } from "../types";

/** 电池借还：现场"扫码 → 借出 / 归还"的完整动线。 */
export const batteryTour: TourDef = {
  key: "battery",
  title: "电池借还",
  roles: ALL_ROLES,
  entry: "/batteries",
  autoStart: true,
  version: 2,
  steps: [
    {
      id: "entry",
      target: "nav-battery",
      title: "入口在物料管理里",
      body: "「物料管理 → 电池借还」。也可以直接扫电池上的二维码进入。",
      placement: "right",
      desktopOnly: true,
    },
    {
      id: "scan",
      target: "battery-scan",
      title: "扫码借还",
      body: "点右上角「扫码借还」扫电池上的二维码（也可以手动输入编号）；手机端会直接调起相机。",
      placement: "bottom",
    },
    {
      id: "active",
      target: "battery-active",
      title: "筛选与在借状态",
      body: "输入电池编号或型号后按回车查询，也可以按状态筛选。顶部四张卡分别显示「在库（全队）」「借出（全队）」「其中逾期未还」和「我在借」。全队统计不受搜索和筛选影响。",
      placement: "top",
    },
    {
      id: "actions",
      target: "battery-actions",
      title: "借出 / 归还",
      body: "点卡片上的「借出」或「归还」。归还前会做一次健康检查，鼓包电池会被拦下。",
      placement: "top",
    },
  ],
};
