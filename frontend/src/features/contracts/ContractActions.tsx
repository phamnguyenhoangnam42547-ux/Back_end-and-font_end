import { useState } from "react";
import {
  getErrorMessage,
  renewContract,
  staffCancelContract,
  staffConfirmContract,
  terminateContract,
  type Contract,
} from "../../services/api";
import { formatDate, vietnamToday } from "../billing/format";
import { addYears, MIN_TERMINATION_REASON } from "./format";
import "../billing/billing.css";
import "./contracts.css";

interface Props {
  contract: Contract;
  onChanged: (contract: Contract) => void;
  /** Nhân viên/quản lý được xác nhận bước đầu của hợp đồng mới. */
  isStaff?: boolean;
}

/** Nhân viên xác nhận hợp đồng mới; gia hạn hoặc chấm dứt hợp đồng đang hiệu lực. */
export default function ContractActions({ contract, onChanged, isStaff = false }: Props) {
  const [mode, setMode] = useState<"renew" | "terminate" | "staff-cancel" | null>(null);
  const [years, setYears] = useState(1);
  const [reason, setReason] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [message, setMessage] = useState("");

  const newEndDate = addYears(contract.endDate, years);
  const active = contract.status === "Active";
  // API cũng chặn: hợp đồng đã qua ngày kết thúc thì sinh viên phải nộp đơn mới.
  const canRenew = active && contract.endDate >= vietnamToday();

  const open = (next: "renew" | "terminate" | "staff-cancel" | null) => {
    setMode(next);
    setReason("");
    setError("");
    setMessage("");
  };

  const run = async (action: () => Promise<Contract>, success: string) => {
    setBusy(true);
    setError("");
    try {
      const updated = await action();
      setMode(null);
      setMessage(success);
      onChanged(updated);
    } catch (err) {
      setError(getErrorMessage(err, "Thao tác không thành công. Vui lòng thử lại."));
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="ct-actions">
      {isStaff && contract.status === "PendingStaffConfirmation" && mode === null && (
        <div className="bl-actions">
          <button
            type="button"
            className="bl-btn bl-btn-primary"
            disabled={busy}
            onClick={() =>
              void run(
                () => staffConfirmContract(contract.id),
                "Đã xác nhận. Chờ sinh viên đồng ý hoặc từ chối."
              )
            }
          >
            Xác nhận hợp đồng
          </button>
          <button
            type="button"
            className="bl-btn bl-btn-ghost"
            disabled={busy}
            onClick={() => open("staff-cancel")}
          >
            Hủy hợp đồng
          </button>
        </div>
      )}

      {mode === "staff-cancel" && (
        <div className="bl-form">
          <div className="bl-field bl-field-wide">
            <label htmlFor="staff-cancel-reason">Lý do hủy (không bắt buộc)</label>
            <input
              id="staff-cancel-reason"
              maxLength={300}
              value={reason}
              onChange={(event) => setReason(event.target.value)}
            />
            <small>Hủy hợp đồng sẽ giải phóng ngay chỗ ở trong phòng.</small>
          </div>
          <div className="bl-actions">
            <button
              type="button"
              className="bl-btn bl-btn-ghost"
              disabled={busy}
              onClick={() => open(null)}
            >
              Quay lại
            </button>
            <button
              type="button"
              className="bl-btn bl-btn-primary"
              disabled={busy}
              onClick={() =>
                void run(
                  () => staffCancelContract(contract.id, reason.trim() || undefined),
                  "Đã hủy hợp đồng và giải phóng chỗ ở."
                )
              }
            >
              Xác nhận hủy
            </button>
          </div>
        </div>
      )}

      {active && mode === null && (
        <div className="bl-actions">
          {canRenew && (
            <button type="button" className="bl-btn bl-btn-ghost" onClick={() => open("renew")}>
              Gia hạn
            </button>
          )}
          <button type="button" className="bl-btn bl-btn-ghost" onClick={() => open("terminate")}>
            Chấm dứt
          </button>
        </div>
      )}

      {mode === "renew" && (
        <div className="bl-form">
          <div className="bl-field bl-field-wide">
            <label htmlFor="renew-years">Gia hạn thêm</label>
            <select
              id="renew-years"
              value={years}
              onChange={(event) => setYears(Number(event.target.value))}
            >
              <option value={1}>1 năm</option>
              <option value={2}>2 năm</option>
            </select>
            <small>Ngày kết thúc mới: {formatDate(newEndDate)}</small>
          </div>
          <div className="bl-actions">
            <button
              type="button"
              className="bl-btn bl-btn-ghost"
              disabled={busy}
              onClick={() => open(null)}
            >
              Quay lại
            </button>
            <button
              type="button"
              className="bl-btn bl-btn-primary"
              disabled={busy}
              onClick={() =>
                void run(
                  () => renewContract(contract.id, { newEndDate }),
                  `Đã gia hạn hợp đồng đến ${formatDate(newEndDate)}.`
                )
              }
            >
              Xác nhận gia hạn
            </button>
          </div>
        </div>
      )}

      {mode === "terminate" && (
        <div className="bl-form">
          <div className="bl-field bl-field-wide">
            <label htmlFor="terminate-reason">Lý do chấm dứt</label>
            <input
              id="terminate-reason"
              maxLength={300}
              value={reason}
              onChange={(event) => setReason(event.target.value)}
            />
            <small>
              Ít nhất {MIN_TERMINATION_REASON} ký tự. Chấm dứt rồi thì không mở lại được.
            </small>
          </div>
          <div className="bl-actions">
            <button
              type="button"
              className="bl-btn bl-btn-ghost"
              disabled={busy}
              onClick={() => open(null)}
            >
              Quay lại
            </button>
            <button
              type="button"
              className="bl-btn bl-btn-primary"
              disabled={busy || reason.trim().length < MIN_TERMINATION_REASON}
              onClick={() =>
                void run(
                  () => terminateContract(contract.id, reason.trim()),
                  "Đã chấm dứt hợp đồng."
                )
              }
            >
              Xác nhận chấm dứt
            </button>
          </div>
        </div>
      )}

      {error && (
        <div className="data-error" role="alert">
          {error}
        </div>
      )}
      {message && (
        <div className="bl-success" role="status">
          {message}
        </div>
      )}
    </div>
  );
}
