import { useEffect, useState } from "react";
import { getErrorMessage, getMyInvoices, type Invoice } from "../../services/api";
import InvoiceDetail from "./InvoiceDetail";
import {
  invoiceStatusClass,
  invoiceStatusLabel,
  isUnpaid,
  money,
  periodLabel,
  roomLabel,
  formatDate,
} from "./format";
import "./billing.css";

/** "Hóa đơn của tôi": sinh viên chỉ xem hóa đơn của chính mình. */
export default function MyInvoicesPage() {
  const [invoices, setInvoices] = useState<Invoice[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState("");
  const [selected, setSelected] = useState<Invoice | null>(null);

  useEffect(() => {
    let cancelled = false;
    getMyInvoices()
      .then((data) => {
        if (!cancelled) setInvoices(data);
      })
      .catch((err: unknown) => {
        if (!cancelled)
          setError(getErrorMessage(err, "Không thể tải hóa đơn của bạn."));
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, []);

  const unpaid = invoices.filter(isUnpaid);
  const unpaidTotal = unpaid.reduce((sum, invoice) => sum + invoice.totalAmount, 0);

  return (
    <section className="content-card table-card">
      <div className="card-heading">
        <div>
          <h3>Hóa đơn của tôi</h3>
          <p>
            {unpaid.length > 0
              ? `Bạn còn ${unpaid.length} hóa đơn chưa thanh toán, tổng ${money(unpaidTotal)}`
              : "Bạn không có hóa đơn nào chưa thanh toán"}
          </p>
        </div>
      </div>

      {error && (
        <div className="data-error" role="alert">
          {error}
        </div>
      )}
      {loading && <div className="loading-line">Đang tải hóa đơn...</div>}
      {!loading && !error && invoices.length === 0 && (
        <div className="empty-table">Bạn chưa có hóa đơn nào.</div>
      )}

      {invoices.length > 0 && (
        <div className="table-scroll">
          <table>
            <thead>
              <tr>
                <th>Kỳ</th>
                <th>Phòng</th>
                <th>Tổng tiền</th>
                <th>Hạn thanh toán</th>
                <th>Trạng thái</th>
                <th>Thao tác</th>
              </tr>
            </thead>
            <tbody>
              {invoices.map((invoice) => (
                <tr key={invoice.id}>
                  <td>{periodLabel(invoice.month, invoice.year)}</td>
                  <td>{roomLabel(invoice.building, invoice.roomNumber)}</td>
                  <td>
                    <strong>{money(invoice.totalAmount)}</strong>
                  </td>
                  <td>{formatDate(invoice.dueDate)}</td>
                  <td>
                    <span className={invoiceStatusClass(invoice)}>
                      {invoiceStatusLabel(invoice)}
                    </span>
                  </td>
                  <td>
                    <button
                      type="button"
                      className="bl-btn bl-btn-small"
                      aria-label={`Xem hóa đơn tháng ${periodLabel(invoice.month, invoice.year)}`}
                      onClick={() => setSelected(invoice)}
                    >
                      Xem
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      {selected && (
        <InvoiceDetail
          invoice={selected}
          canPay={false}
          onClose={() => setSelected(null)}
        />
      )}
    </section>
  );
}
