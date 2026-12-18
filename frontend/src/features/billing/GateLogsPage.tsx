import { useEffect, useState } from "react";
import {
  getErrorMessage,
  getGateLogs,
  type GateLog,
  type GateLogFilters,
} from "../../services/api";
import { formatDateTime } from "./format";
import "./billing.css";

/** Lịch sử ra vào cổng: lọc theo kết quả, khoảng ngày (giờ Việt Nam) và mã sinh viên. */
export default function GateLogsPage() {
  const [result, setResult] = useState("");
  const [from, setFrom] = useState("");
  const [to, setTo] = useState("");
  const [studentCode, setStudentCode] = useState("");
  const [logs, setLogs] = useState<GateLog[]>([]);
  const [settledKey, setSettledKey] = useState<string | null>(null);
  const [error, setError] = useState("");
  const filterKey = `${result}|${from}|${to}|${studentCode}`;
  const loading = settledKey !== filterKey;

  useEffect(() => {
    let cancelled = false;
    const filters: GateLogFilters = {};
    if (result) filters.granted = result === "granted";
    if (from) filters.from = from;
    if (to) filters.to = to;
    if (studentCode.trim()) filters.studentCode = studentCode.trim();

    getGateLogs(100, filters)
      .then((data) => {
        if (!cancelled) {
          setLogs(data);
          setError("");
        }
      })
      .catch((err: unknown) => {
        if (!cancelled) setError(getErrorMessage(err, "Không thể tải lịch sử ra vào."));
      })
      .finally(() => {
        if (!cancelled) setSettledKey(filterKey);
      });
    return () => {
      cancelled = true;
    };
  }, [result, from, to, studentCode, filterKey]);

  return (
    <section className="content-card table-card">
      <div className="card-heading">
        <div>
          <h3>Lịch sử ra vào</h3>
          <p>{logs.length} lượt quét gần nhất</p>
        </div>
      </div>

      <div className="bl-filters">
        <div className="bl-field">
          <label htmlFor="gate-result">Kết quả</label>
          <select id="gate-result" value={result} onChange={(event) => setResult(event.target.value)}>
            <option value="">Tất cả</option>
            <option value="granted">Cho vào</option>
            <option value="denied">Từ chối</option>
          </select>
        </div>
        <div className="bl-field">
          <label htmlFor="gate-from">Từ ngày</label>
          <input id="gate-from" type="date" value={from} onChange={(event) => setFrom(event.target.value)} />
        </div>
        <div className="bl-field">
          <label htmlFor="gate-to">Đến ngày</label>
          <input id="gate-to" type="date" value={to} onChange={(event) => setTo(event.target.value)} />
        </div>
        <div className="bl-field">
          <label htmlFor="gate-student">Mã sinh viên</label>
          <input
            id="gate-student"
            placeholder="Ví dụ SV001"
            value={studentCode}
            onChange={(event) => setStudentCode(event.target.value)}
          />
        </div>
      </div>

      {error && (
        <div className="data-error" role="alert">
          {error}
        </div>
      )}
      {loading && <div className="loading-line">Đang tải lịch sử...</div>}
      {!loading && !error && logs.length === 0 && (
        <div className="empty-table">Không có lượt quét nào phù hợp.</div>
      )}

      {logs.length > 0 && (
        <div className="table-scroll">
          <table>
            <thead>
              <tr>
                <th>Thời gian</th>
                <th>Sinh viên</th>
                <th>Phòng</th>
                <th>Kết quả</th>
                <th>Lý do</th>
              </tr>
            </thead>
            <tbody>
              {logs.map((log, index) => (
                <tr key={log.id ?? index}>
                  <td>{formatDateTime(log.scannedAtUtc)}</td>
                  <td>
                    {log.studentName ? (
                      <>
                        <strong>{log.studentName}</strong>
                        <div className="muted-text">{log.studentCode}</div>
                      </>
                    ) : (
                      "—"
                    )}
                  </td>
                  <td>{log.room ?? "—"}</td>
                  <td>
                    <span className={log.granted ? "status-pill" : "status-pill danger"}>
                      {log.granted ? "Cho vào" : "Từ chối"}
                    </span>
                  </td>
                  <td>{log.reason ?? "—"}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </section>
  );
}
