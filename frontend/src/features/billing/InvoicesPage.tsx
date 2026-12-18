import { useEffect, useMemo, useState } from "react";
import {
  getErrorMessage,
  getInvoices,
  type Invoice,
  type InvoiceFilters,
} from "../../services/api";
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

const MONTHS = Array.from({ length: 12 }, (_, index) => index + 1);

/** Danh sách hóa đơn cho nhân viên: lọc theo kỳ và trạng thái, xem chi tiết, thu tiền. */
export default function InvoicesPage() {
  const [month, setMonth] = useState("");
  const [year, setYear] = useState("");
  const [status, setStatus] = useState("");
  const [invoices, setInvoices] = useState<Invoice[]>([]);
  const [settledKey, setSettledKey] = useState<string | null>(null);
  const [error, setError] = useState("");
  const [selected, setSelected] = useState<Invoice | null>(null);
  const filterKey = `${month}|${year}|${status}`;
  const loading = settledKey !== filterKey;

  useEffect(() => {
    let cancelled = false;
    const filters: InvoiceFilters = {};
    if (month) filters.month = Number(month);
    if (year && Number(year) > 0) filters.year = Number(year);
    if (status) filters.status = status;

    getInvoices(filters)
      .then((data) => {
        if (!cancelled) {
          setInvoices(data);
          setError("");
        }
      })
      .catch((err: unknown) => {
        if (!cancelled)
          setError(getErrorMessage(err, "Không thể tải danh sách hóa đơn."));
      })
      .finally(() => {
        if (!cancelled) setSettledKey(filterKey);
      });

    return () => {
      cancelled = true;
    };
  }, [month, year, status, filterKey]);

  const unpaidTotal = useMemo(
    () =>
      invoices.filter(isUnpaid).reduce((sum, invoice) => sum + invoice.totalAmount, 0),
    [invoices]
  );

  const handlePaid = (paid: Invoice) => {
    setInvoices((list) => list.map((item) => (item.id === paid.id ? paid : item)));
  };

  return (
    <section className="content-card table-card">
      <div className="card-heading">
        <div>
          <h3>Quản lý hóa đơn</h3>
          <p>
            {invoices.length} hóa đơn · Còn phải thu: <strong>{money(unpaidTotal)}</strong>
          </p>
        </div>
      </div>

      <div className="bl-filters">
        <div className="bl-field">
          <label htmlFor="invoice-month">Tháng</label>
          <select
            id="invoice-month"
            value={month}
            onChange={(event) => setMonth(event.target.value)}
          >
            <option value="">Tất cả</option>
            {MONTHS.map((m) => (
              <option key={m} value={m}>
                Tháng {m}
              </option>
            ))}
          </select>
        </div>
        <div className="bl-field">
          <label htmlFor="invoice-year">Năm</label>
          <input
            id="invoice-year"
            type="number"
            min="2000"
            max="2100"
            placeholder="Tất cả"
            value={year}
            onChange={(event) => setYear(event.target.value)}
          />
        </div>
        <div className="bl-field">
          <label htmlFor="invoice-status">Trạng thái</label>
          <select
            id="invoice-status"
            value={status}
            onChange={(event) => setStatus(event.target.value)}
          >
            <option value="">Tất cả</option>
            <option value="Unpaid">Chưa thanh toán</option>
            <option value="Paid">Đã thanh toán</option>
          </select>
        </div>
      </div>

      {error && (
        <div className="data-error" role="alert">
          {error}
        </div>
      )}
      {loading && <div className="loading-line">Đang tải hóa đơn...</div>}

      {!loading && !error && invoices.length === 0 && (
        <div className="empty-table">Không có hóa đơn nào phù hợp.</div>
      )}

      {invoices.length > 0 && (
        <div className="table-scroll">
          <table>
            <thead>
              <tr>
                <th>Sinh viên</th>
                <th>Phòng</th>
                <th>Kỳ</th>
                <th>Tổng tiền</th>
                <th>Hạn thanh toán</th>
                <th>Trạng thái</th>
                <th>Thao tác</th>
              </tr>
            </thead>
            <tbody>
              {invoices.map((invoice) => (
                <tr key={invoice.id}>
                  <td>
                    <strong>{invoice.studentName}</strong>
                    <div className="muted-text">{invoice.studentCode}</div>
                  </td>
                  <td>{roomLabel(invoice.building, invoice.roomNumber)}</td>
                  <td>{periodLabel(invoice.month, invoice.year)}</td>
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
                      aria-label={`Chi tiết hóa đơn ${invoice.studentName} ${periodLabel(invoice.month, invoice.year)}`}
                      onClick={() => setSelected(invoice)}
                    >
                      Chi tiết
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
          canPay
          onClose={() => setSelected(null)}
          onPaid={handlePaid}
        />
      )}
    </section>
  );
}
