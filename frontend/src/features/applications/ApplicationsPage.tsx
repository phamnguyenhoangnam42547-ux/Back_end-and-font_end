import { useEffect, useState } from "react";
import {
  getApplications,
  getErrorMessage,
  type ApplicationStatus,
  type Contract,
  type DormApplication,
} from "../../services/api";
import ContractDocumentView from "../contracts/ContractDocumentView";
import { formatDate, formatDateTime } from "../billing/format";
import ReviewDialog from "./ReviewDialog";
import { statusClass, statusLabels } from "./format";
import "../billing/billing.css";
import "./applications.css";

/** Nhân viên xem đơn đăng ký, duyệt (xếp phòng, tạo hợp đồng) hoặc từ chối. */
export default function ApplicationsPage({ onChanged }: { onChanged?: () => void }) {
  const [status, setStatus] = useState<ApplicationStatus | "">("Pending");
  const [version, setVersion] = useState(0);
  const [applications, setApplications] = useState<DormApplication[] | null>(null);
  const [error, setError] = useState("");
  const [message, setMessage] = useState("");
  const [selected, setSelected] = useState<DormApplication | null>(null);
  const [newContract, setNewContract] = useState<Contract | null>(null);
  const [documentOpen, setDocumentOpen] = useState(false);

  useEffect(() => {
    let cancelled = false;
    getApplications(status || undefined)
      .then((data) => {
        if (cancelled) return;
        setApplications(data);
        setError("");
      })
      .catch((err: unknown) => {
        if (!cancelled) setError(getErrorMessage(err, "Không thể tải đơn đăng ký."));
      });
    return () => {
      cancelled = true;
    };
  }, [status, version]);

  const handleDone = (text: string, contract: Contract | null) => {
    setSelected(null);
    setMessage(text);
    setNewContract(contract);
    setVersion((value) => value + 1);
    onChanged?.();
  };

  return (
    <section className="content-card table-card">
      <div className="card-heading">
        <div>
          <h3>Đơn đăng ký ở ký túc xá</h3>
          <p>{applications ? `${applications.length} đơn` : "Đang tải đơn..."}</p>
        </div>
      </div>

      <div className="bl-filters">
        <div className="bl-field">
          <label htmlFor="app-status">Trạng thái</label>
          <select
            id="app-status"
            value={status}
            onChange={(event) => setStatus(event.target.value as ApplicationStatus | "")}
          >
            {Object.entries(statusLabels).map(([value, label]) => (
              <option key={value} value={value}>
                {label}
              </option>
            ))}
            <option value="">Tất cả</option>
          </select>
        </div>
      </div>

      {error && (
        <div className="data-error" role="alert">
          {error}
        </div>
      )}
      {message && (
        <div className="bl-success" role="status">
          {message}{" "}
          {newContract && (
            <button
              type="button"
              className="bl-btn bl-btn-small"
              onClick={() => setDocumentOpen(true)}
            >
              Xem và in hợp đồng
            </button>
          )}
        </div>
      )}

      {applications?.length === 0 && <div className="empty-table">Không có đơn nào.</div>}
      {applications && applications.length > 0 && (
        <div className="table-scroll">
          <table>
            <thead>
              <tr>
                <th>Sinh viên</th>
                <th>Nộp lúc</th>
                <th>Thời gian ở</th>
                <th>Loại phòng</th>
                <th>Trạng thái</th>
                <th>Thao tác</th>
              </tr>
            </thead>
            <tbody>
              {applications.map((item) => (
                <tr key={item.id}>
                  <td>
                    <strong>{item.studentName}</strong>
                    <div className="muted-text">{item.studentCode}</div>
                  </td>
                  <td>{formatDateTime(item.submittedAtUtc)}</td>
                  <td>
                    {formatDate(item.startDate)} - {formatDate(item.endDate)}
                  </td>
                  <td>{item.preferredRoomType ?? "—"}</td>
                  <td>
                    <span className={statusClass(item.status)}>{statusLabels[item.status]}</span>
                    {item.rejectReason && (
                      <div className="muted-text app-reason">Lý do: {item.rejectReason}</div>
                    )}
                  </td>
                  <td>
                    {item.status === "Pending" ? (
                      <button
                        type="button"
                        className="bl-btn bl-btn-small"
                        aria-label={`Xét duyệt đơn của ${item.studentName}`}
                        onClick={() => {
                          setMessage("");
                          setSelected(item);
                        }}
                      >
                        Xét duyệt
                      </button>
                    ) : (
                      "—"
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      {selected && (
        <ReviewDialog
          application={selected}
          onClose={() => setSelected(null)}
          onDone={handleDone}
        />
      )}
      {documentOpen && newContract && (
        <ContractDocumentView contractId={newContract.id} onClose={() => setDocumentOpen(false)} />
      )}
    </section>
  );
}
