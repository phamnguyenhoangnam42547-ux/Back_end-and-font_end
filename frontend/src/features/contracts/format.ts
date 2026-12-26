/** Thời hạn ghi trên hợp đồng: theo năm, theo tháng nếu tròn tháng, nếu không thì theo ngày. */
export const durationLabel = (months: number | null, days: number) => {
  if (!months) return `${days} ngày`;
  return months % 12 === 0 ? `${months / 12} năm (${months} tháng)` : `${months} tháng`;
};

/** Giống quy tắc ở API (Contract.MinTerminationReasonLength). */
export const MIN_TERMINATION_REASON = 5;

/** Cộng số năm vào ngày yyyy-MM-dd; 29/02 thành 28/02 nếu năm mới không nhuận. */
export const addYears = (iso: string, years: number) => {
  const [year, month, day] = iso.slice(0, 10).split("-").map(Number);
  const lastDay = new Date(Date.UTC(year + years, month, 0)).getUTCDate();
  return new Date(Date.UTC(year + years, month - 1, Math.min(day, lastDay)))
    .toISOString()
    .slice(0, 10);
};

/** yyyy-MM-dd -> "ngày 04 tháng 01 năm 2027" */
export const longDate = (iso: string) => {
  const [year, month, day] = iso.slice(0, 10).split("-");
  return `ngày ${day} tháng ${month} năm ${year}`;
};

const statusLabels: Record<string, string> = {
  Active: "Đang hiệu lực",
  Expired: "Hết hạn",
  Terminated: "Đã chấm dứt",
  PendingStaffConfirmation: "Chờ nhân viên xác nhận",
  PendingStudentConfirmation: "Chờ sinh viên xác nhận",
  Rejected: "Sinh viên đã từ chối",
};

export const contractStatusLabel = (status: string) => statusLabels[status] ?? status;
