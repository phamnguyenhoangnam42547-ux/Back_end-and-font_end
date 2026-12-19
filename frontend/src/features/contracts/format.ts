/** Thời hạn ghi trên hợp đồng: theo năm, theo tháng nếu tròn tháng, nếu không thì theo ngày. */
export const durationLabel = (months: number | null, days: number) => {
  if (!months) return `${days} ngày`;
  return months % 12 === 0 ? `${months / 12} năm (${months} tháng)` : `${months} tháng`;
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
};

export const contractStatusLabel = (status: string) => statusLabels[status] ?? status;
