import { useState } from "react";
import { X } from "lucide-react";
import { getErrorMessage, payInvoice, type Invoice } from "../../services/api";
import {
  formatDate,
  formatDateTime,
  invoiceStatusClass,
  invoiceStatusLabel,
  isUnpaid,
  money,
  periodLabel,
  roomLabel,
} from "./format";
import "./billing.css";

interface Props {
  invoice: Invoice;
  /** Chỉ nhân viên (Admin/Manager) mới được thu tiền. */
  canPay: boolean;
  onClose: () => void;
  onPaid?: (invoice: Invoice) => void;
}

/** Chi tiết một hóa đơn; nhân viên có thể thu tiền (thanh toán giả lập) ngay tại đây. */
export default function InvoiceDetail({ invoice, canPay, onClose, onPaid }: Props) {
  const [current, setCurrent] = useState(invoice);
  const [confirming, setConfirming] = useState(false);
  const [paying, setPaying] = useState(false);
  const [error, setError] = useState("");

  const handlePay = async () => {
    setPaying(true);
    setError("");
    try {
      const paid = await payInvoice(current.id);
      setCurrent(paid);
      setConfirming(false);
      onPaid?.(paid);
    } catch (err) {
      setError(getErrorMessage(err, "Không thể ghi nhận thanh toán. Vui lòng thử lại."));
    } finally {
      setPaying(false);
    }
  };

  return (
    <div className="modal-overlay" role="presentation" onClick={onClose}>
      <div
        className="bl-modal"
        role="dialog"
        aria-modal="true"
        aria-labelledby="invoice-detail-title"
        onClick={(event) => event.stopPropagation()}
      >
        <header className="bl-modal-head">
          <div>
            <h3 id="invoice-detail-title">
              Hóa đơn tháng {periodLabel(current.month, current.year)}
            </h3>
            <p>
              {current.studentName} · {current.studentCode} ·{" "}
              {roomLabel(current.building, current.roomNumber)}
            </p>
          </div>
          <button
            type="button"
            className="bl-icon-btn"
            aria-label="Đóng hộp thoại"
            onClick={onClose}
          >
            <X size={18} />
          </button>
        </header>

        <dl className="bl-lines">
          <div className="bl-line">
            <dt>
              Tiền điện <small>({current.electricKwh} kWh)</small>
            </dt>
            <dd>{money(current.electricAmount)}</dd>
          </div>
          <div className="bl-line">
            <dt>
              Tiền nước <small>({current.waterM3} m³)</small>
            </dt>
            <dd>{money(current.waterAmount)}</dd>
          </div>
          <div className="bl-line">
            <dt>Tiền phòng</dt>
            <dd>{money(current.roomFee)}</dd>
          </div>
          <div className="bl-line bl-line-total">
            <dt>Tổng cộng</dt>
            <dd>{money(current.totalAmount)}</dd>
          </div>
        </dl>

        <div className="bl-meta">
          <div>
            <span>Trạng thái</span>
            <strong className={invoiceStatusClass(current)}>
              {invoiceStatusLabel(current)}
            </strong>
          </div>
          <div>
            <span>Hạn thanh toán</span>
            <strong>{formatDate(current.dueDate)}</strong>
          </div>
          <div>
            <span>Đã thanh toán lúc</span>
            <strong>{formatDateTime(current.paidAtUtc)}</strong>
          </div>
        </div>

        {error && (
          <div className="data-error" role="alert">
            {error}
          </div>
        )}

        <footer className="bl-modal-foot">
          {canPay && isUnpaid(current) && !confirming && (
            <button
              type="button"
              className="bl-btn bl-btn-primary"
              onClick={() => setConfirming(true)}
            >
              Thu tiền
            </button>
          )}

          {canPay && isUnpaid(current) && confirming && (
            <>
              <p className="bl-confirm-text">
                Xác nhận đã thu <strong>{money(current.totalAmount)}</strong> từ{" "}
                {current.studentName}?
              </p>
              <button
                type="button"
                className="bl-btn bl-btn-ghost"
                onClick={() => setConfirming(false)}
                disabled={paying}
              >
                Hủy
              </button>
              <button
                type="button"
                className="bl-btn bl-btn-primary"
                onClick={() => void handlePay()}
                disabled={paying}
              >
                {paying ? "Đang ghi nhận..." : "Xác nhận thanh toán"}
              </button>
            </>
          )}

          {!(canPay && isUnpaid(current)) && (
            <button type="button" className="bl-btn bl-btn-ghost" onClick={onClose}>
              Đóng
            </button>
          )}
        </footer>
      </div>
    </div>
  );
}
