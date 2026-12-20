import { useEffect, useState } from "react";
import {
  getContractHistory,
  getErrorMessage,
  type Contract,
  type ContractHistoryItem,
} from "../../services/api";
import { formatDate, formatDateTime } from "../billing/format";
import "./contracts.css";

/** Nội dung một dòng lịch sử, ví dụ "Gia hạn từ 19/12/2027 đến 19/12/2028". */
const describe = (item: ContractHistoryItem) => {
  switch (item.action) {
    case "Created":
      return `Tạo hợp đồng, kết thúc ngày ${formatDate(item.endDate)}`;
    case "Renewed":
      return `Gia hạn từ ${formatDate(item.oldEndDate)} đến ${formatDate(item.endDate)}`;
    case "Terminated":
      return item.note ? `Chấm dứt. Lý do: ${item.note}` : "Chấm dứt";
    case "Expired":
      return "Hết hạn";
    case "Transferred":
      return item.note ? `Chuyển phòng: ${item.note}` : "Chuyển phòng";
  }
};

/** Lịch sử hợp đồng: ai đã tạo, gia hạn, chấm dứt và vào lúc nào. */
export default function ContractHistory({ contract }: { contract: Contract }) {
  const [items, setItems] = useState<ContractHistoryItem[] | null>(null);
  const [error, setError] = useState("");

  // Gia hạn đổi ngày kết thúc, chấm dứt đổi trạng thái: khi đó tải lại lịch sử.
  useEffect(() => {
    let cancelled = false;
    getContractHistory(contract.id)
      .then((data) => {
        if (cancelled) return;
        setItems(data);
        setError("");
      })
      .catch((err: unknown) => {
        if (!cancelled) setError(getErrorMessage(err, "Không thể tải lịch sử hợp đồng."));
      });
    return () => {
      cancelled = true;
    };
  }, [contract.id, contract.roomId, contract.endDate, contract.status]);

  return (
    <section className="ct-history">
      <h4>Lịch sử hợp đồng</h4>
      {error && (
        <div className="data-error" role="alert">
          {error}
        </div>
      )}
      {items?.length === 0 && <small>Chưa có lịch sử được ghi lại.</small>}
      <ul>
        {items?.map((item) => (
          <li key={`${item.action}-${item.occurredAtUtc}`}>
            {describe(item)}
            <small>
              {formatDateTime(item.occurredAtUtc)} · {item.performedBy ?? "Hệ thống"}
            </small>
          </li>
        ))}
      </ul>
    </section>
  );
}
