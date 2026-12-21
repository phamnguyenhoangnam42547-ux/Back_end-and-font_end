import type { ApplicationStatus, StayTerm } from "../../services/api";

export const termLabels: Record<StayTerm, string> = {
  OneYear: "1 năm",
  TwoYears: "2 năm",
};

export const statusLabels: Record<ApplicationStatus, string> = {
  Pending: "Chờ duyệt",
  Approved: "Đã duyệt",
  Rejected: "Bị từ chối",
  Cancelled: "Đã hủy",
};

export const statusClass = (status: ApplicationStatus) => {
  if (status === "Approved") return "status-pill";
  return status === "Pending" ? "status-pill warning" : "status-pill danger";
};

/** Giống quy tắc ở API (DormApplication.MinRejectReasonLength). */
export const MIN_REJECT_REASON = 5;
