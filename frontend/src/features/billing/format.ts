import type { Invoice } from "../../services/api";

const VIETNAM_TZ = "Asia/Ho_Chi_Minh";

export const money = (value: number) =>
  new Intl.NumberFormat("vi-VN", {
    style: "currency",
    currency: "VND",
    maximumFractionDigits: 0,
  }).format(value);

export const periodLabel = (month: number, year: number) =>
  `${String(month).padStart(2, "0")}/${year}`;

/** Ngày hiện tại theo giờ Việt Nam, dạng yyyy-MM-dd. */
export const vietnamToday = () =>
  new Date().toLocaleDateString("sv-SE", { timeZone: VIETNAM_TZ });

/** yyyy-MM-dd -> dd/MM/yyyy */
export const formatDate = (iso?: string | null) =>
  iso ? iso.slice(0, 10).split("-").reverse().join("/") : "—";

/** Thời điểm UTC từ API -> giờ Việt Nam. */
export const formatDateTime = (iso?: string | null) => {
  if (!iso) return "—";
  const hasZone = /(Z|[+-]\d{2}:?\d{2})$/.test(iso);
  const date = new Date(hasZone ? iso : `${iso}Z`);
  return Number.isNaN(date.getTime())
    ? "—"
    : date.toLocaleString("vi-VN", { timeZone: VIETNAM_TZ });
};

export const isUnpaid = (invoice: Pick<Invoice, "status">) =>
  invoice.status === "Unpaid";

export const isOverdue = (
  invoice: Pick<Invoice, "status" | "dueDate">,
  today: string = vietnamToday()
) => isUnpaid(invoice) && invoice.dueDate.slice(0, 10) < today;

export const invoiceStatusLabel = (
  invoice: Pick<Invoice, "status" | "dueDate">,
  today?: string
) => {
  if (invoice.status === "Paid") return "Đã thanh toán";
  return isOverdue(invoice, today) ? "Quá hạn" : "Chưa thanh toán";
};

export const invoiceStatusClass = (
  invoice: Pick<Invoice, "status" | "dueDate">,
  today?: string
) => {
  if (invoice.status === "Paid") return "status-pill";
  return isOverdue(invoice, today) ? "status-pill danger" : "status-pill warning";
};

export const roomLabel = (building: string, number: string) =>
  `${building} - ${number}`;
