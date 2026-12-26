import { useEffect, useState } from "react";
import {
  cancelApplication,
  getErrorMessage,
  getMyApplications,
  getMyContracts,
  submitApplication,
  type Contract,
  type DormApplication,
  type StayTerm,
} from "../../services/api";
import { formatDate, formatDateTime, vietnamToday } from "../billing/format";
import { statusClass, statusLabels, termLabels } from "./format";
import "../billing/billing.css";
import "./applications.css";

interface Data {
  applications: DormApplication[];
  contracts: Contract[];
}

/** "Đơn đăng ký của tôi": sinh viên nộp đơn, theo dõi kết quả và hủy đơn đang chờ. */
export default function MyApplicationsPage() {
  const [data, setData] = useState<Data | null>(null);
  // Tăng lên để tải lại dữ liệu sau khi nộp hoặc hủy đơn.
  const [version, setVersion] = useState(0);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [message, setMessage] = useState("");

  const [startDate, setStartDate] = useState(vietnamToday());
  const [term, setTerm] = useState<StayTerm>("OneYear");
  const [roomType, setRoomType] = useState("");
  const [note, setNote] = useState("");

  useEffect(() => {
    let cancelled = false;
    Promise.all([getMyApplications(), getMyContracts()])
      .then(([applications, contracts]) => {
        if (!cancelled) setData({ applications, contracts });
      })
      .catch((err: unknown) => {
        if (!cancelled) setError(getErrorMessage(err, "Không thể tải đơn đăng ký của bạn."));
      });
    return () => {
      cancelled = true;
    };
  }, [version]);

  const run = async (action: () => Promise<unknown>, success: string) => {
    setBusy(true);
    setError("");
    setMessage("");
    try {
      await action();
      setMessage(success);
    } catch (err) {
      setError(getErrorMessage(err, "Thao tác không thành công. Vui lòng thử lại."));
    } finally {
      setBusy(false);
      setVersion((value) => value + 1);
    }
  };

  const handleSubmit = (event: React.FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    void run(
      () =>
        submitApplication({
          startDate,
          term,
          preferredRoomType: roomType || null,
          note: note.trim() || null,
        }),
      "Đã nộp đơn. Vui lòng chờ ban quản lý xét duyệt."
    );
  };

  // API cũng kiểm tra hai quy tắc này; ở đây chỉ để giải thích sớm cho sinh viên.
  const hasPending = data?.applications.some((item) => item.status === "Pending");
  const activeContract = data?.contracts.find(
    (item) => item.status === "Active" && item.endDate >= vietnamToday()
  );
  // Đơn đã duyệt nhưng hợp đồng chưa được hai bên xác nhận: cũng không được nộp đơn mới.
  const awaitingContract = data?.contracts.find(
    (item) =>
      item.status === "PendingStaffConfirmation" || item.status === "PendingStudentConfirmation"
  );

  return (
    <>
      <section className="content-card">
        <div className="card-heading">
          <div>
            <h3>Nộp đơn đăng ký ở ký túc xá</h3>
            <p>Ban quản lý sẽ xếp phòng khi duyệt đơn</p>
          </div>
        </div>

        {!data && !error && <div className="loading-line">Đang tải...</div>}

        {activeContract && (
          <p>
            Bạn đang có hợp đồng {activeContract.contractNumber} đến ngày{" "}
            {formatDate(activeContract.endDate)}. Muốn ở tiếp, bạn liên hệ ban quản lý để gia hạn.
          </p>
        )}
        {!activeContract && awaitingContract && (
          <p>
            Bạn đang có hợp đồng {awaitingContract.contractNumber} chờ xác nhận. Hãy hoàn tất hợp đồng đó
            trong mục "Hợp đồng của tôi" trước khi nộp đơn mới.
          </p>
        )}
        {!activeContract && hasPending && (
          <p>Bạn đã có một đơn đang chờ duyệt. Muốn sửa, hãy hủy đơn đó rồi nộp lại.</p>
        )}

        {data && !activeContract && !awaitingContract && !hasPending && (
          <form className="bl-form" onSubmit={handleSubmit}>
            <div className="bl-field">
              <label htmlFor="app-start">Ngày bắt đầu ở</label>
              <input
                id="app-start"
                type="date"
                required
                min={vietnamToday()}
                value={startDate}
                onChange={(event) => setStartDate(event.target.value)}
              />
            </div>
            <div className="bl-field">
              <label htmlFor="app-term">Thời hạn</label>
              <select
                id="app-term"
                value={term}
                onChange={(event) => setTerm(event.target.value as StayTerm)}
              >
                {Object.entries(termLabels).map(([value, label]) => (
                  <option key={value} value={value}>
                    {label}
                  </option>
                ))}
              </select>
            </div>
            <div className="bl-field">
              <label htmlFor="app-room-type">Loại phòng mong muốn</label>
              <select
                id="app-room-type"
                value={roomType}
                onChange={(event) => setRoomType(event.target.value)}
              >
                <option value="">Phòng nào cũng được</option>
                <option value="Phòng 2 người">Phòng 2 người</option>
                <option value="Phòng 4 người">Phòng 4 người</option>
                <option value="Phòng 6 người">Phòng 6 người</option>
              </select>
            </div>
            <div className="bl-field bl-field-wide">
              <label htmlFor="app-note">Ghi chú (không bắt buộc)</label>
              <input
                id="app-note"
                maxLength={500}
                value={note}
                onChange={(event) => setNote(event.target.value)}
              />
            </div>
            <div className="bl-actions">
              <button type="submit" className="bl-btn bl-btn-primary" disabled={busy}>
                {busy ? "Đang gửi..." : "Nộp đơn"}
              </button>
            </div>
          </form>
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
      </section>

      {data && (
        <section className="content-card table-card">
          <div className="card-heading">
            <div>
              <h3>Đơn đã nộp</h3>
              <p>{data.applications.length} đơn</p>
            </div>
          </div>
          {data.applications.length === 0 ? (
            <div className="empty-table">Bạn chưa nộp đơn nào.</div>
          ) : (
            <div className="table-scroll">
              <table>
                <thead>
                  <tr>
                    <th>Nộp lúc</th>
                    <th>Thời gian ở</th>
                    <th>Loại phòng</th>
                    <th>Trạng thái</th>
                    <th>Thao tác</th>
                  </tr>
                </thead>
                <tbody>
                  {data.applications.map((item) => (
                    <tr key={item.id}>
                      <td>{formatDateTime(item.submittedAtUtc)}</td>
                      <td>
                        {formatDate(item.startDate)} - {formatDate(item.endDate)}
                      </td>
                      <td>{item.preferredRoomType ?? "—"}</td>
                      <td>
                        <span className={statusClass(item.status)}>
                          {statusLabels[item.status]}
                        </span>
                        {item.rejectReason && (
                          <div className="muted-text app-reason">Lý do: {item.rejectReason}</div>
                        )}
                      </td>
                      <td>
                        {item.status === "Pending" ? (
                          <button
                            type="button"
                            className="bl-btn bl-btn-small"
                            disabled={busy}
                            onClick={() =>
                              void run(() => cancelApplication(item.id), "Đã hủy đơn.")
                            }
                          >
                            Hủy đơn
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
        </section>
      )}
    </>
  );
}
