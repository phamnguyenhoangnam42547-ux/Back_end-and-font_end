import { useCallback, useEffect, useState } from "react";
import {
  deleteReading,
  generateInvoices,
  getErrorMessage,
  getReadings,
  getRooms,
  previewInvoices,
  recordReading,
  type BillPreview,
  type Room,
  type UtilityReading,
} from "../../services/api";
import { formatDateTime, money, periodLabel, roomLabel } from "./format";
import "./billing.css";

const now = new Date();

/** Parse một ô nhập số; "" -> undefined, không phải số -> NaN. */
const toNumber = (text: string) => (text.trim() === "" ? undefined : Number(text));

/** Nhập chỉ số điện nước của phòng, tính thử tiền từng sinh viên rồi tạo hóa đơn. */
export default function ReadingsPage() {
  const [rooms, setRooms] = useState<Room[]>([]);
  const [roomId, setRoomId] = useState("");
  const [month, setMonth] = useState(String(now.getMonth() + 1));
  const [year, setYear] = useState(String(now.getFullYear()));
  const [electric, setElectric] = useState("");
  const [water, setWater] = useState("");

  const [history, setHistory] = useState<UtilityReading[]>([]);
  const [preview, setPreview] = useState<BillPreview | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [message, setMessage] = useState("");

  useEffect(() => {
    getRooms()
      .then(setRooms)
      .catch((err: unknown) => setError(getErrorMessage(err, "Không thể tải danh sách phòng.")));
  }, []);

  const loadHistory = useCallback(async (id: string) => {
    if (!id) return;
    try {
      setHistory(await getReadings({ roomId: id }));
    } catch (err) {
      setError(getErrorMessage(err, "Không thể tải lịch sử chỉ số."));
    }
  }, []);

  useEffect(() => {
    if (!roomId) return;
    let cancelled = false;
    getReadings({ roomId })
      .then((data) => {
        if (!cancelled) setHistory(data);
      })
      .catch((err: unknown) => {
        if (!cancelled) setError(getErrorMessage(err, "Không thể tải lịch sử chỉ số."));
      });
    return () => {
      cancelled = true;
    };
  }, [roomId]);

  const visibleHistory = roomId ? history : [];
  const lastReading = visibleHistory[0];

  /** Kiểm tra form; trả về yêu cầu gửi lên API hoặc null nếu có lỗi. */
  const buildRequest = () => {
    setError("");
    setMessage("");
    const m = Number(month);
    const y = Number(year);
    const e = toNumber(electric);
    const w = toNumber(water);

    if (!roomId) return fail("Vui lòng chọn phòng.");
    if (!Number.isInteger(m) || m < 1 || m > 12) return fail("Tháng phải từ 1 đến 12.");
    if (!Number.isInteger(y) || y < 2000 || y > 2100) return fail("Năm không hợp lệ.");
    if ((e !== undefined && Number.isNaN(e)) || (w !== undefined && Number.isNaN(w)))
      return fail("Chỉ số điện và nước phải là số.");
    if ((e !== undefined && e < 0) || (w !== undefined && w < 0))
      return fail("Chỉ số không được âm.");
    return { roomId, month: m, year: y, electricReading: e, waterReading: w };
  };

  const fail = (text: string) => {
    setError(text);
    return null;
  };

  const run = async (action: (request: NonNullable<ReturnType<typeof buildRequest>>) => Promise<void>) => {
    const request = buildRequest();
    if (!request) return;
    setBusy(true);
    try {
      await action(request);
    } catch (err) {
      setError(getErrorMessage(err, "Thao tác không thành công. Vui lòng thử lại."));
    } finally {
      setBusy(false);
    }
  };

  const handlePreview = () =>
    run(async (request) => {
      setPreview(await previewInvoices(request));
    });

  const handleRecord = () =>
    run(async (request) => {
      if (request.electricReading === undefined || request.waterReading === undefined) {
        setError("Cần nhập cả chỉ số điện và chỉ số nước để ghi.");
        return;
      }
      await recordReading({
        roomId: request.roomId,
        month: request.month,
        year: request.year,
        electricReading: request.electricReading,
        waterReading: request.waterReading,
      });
      setPreview(null);
      setMessage(`Đã ghi chỉ số tháng ${periodLabel(request.month, request.year)}.`);
      await loadHistory(roomId);
    });

  const handleGenerate = () =>
    run(async (request) => {
      const created = await generateInvoices(request);
      setPreview(null);
      setMessage(`Đã tạo ${created.length} hóa đơn tháng ${periodLabel(request.month, request.year)}.`);
      await loadHistory(roomId);
    });

  const handleDeleteReading = async (reading: UtilityReading) => {
    setBusy(true);
    setError("");
    setMessage("");
    try {
      await deleteReading(reading.id);
      setPreview(null);
      setMessage(`Đã xóa chỉ số tháng ${periodLabel(reading.month, reading.year)}.`);
      await loadHistory(roomId);
    } catch (err) {
      setError(getErrorMessage(err, "Không thể xóa chỉ số này (có thể đã lập hóa đơn)."));
    } finally {
      setBusy(false);
    }
  };

  return (
    <>
      <section className="content-card">
        <div className="card-heading">
          <div>
            <h3>Chỉ số điện nước</h3>
            <p>Nhập chỉ số công tơ của phòng, tính thử rồi tạo hóa đơn cho từng sinh viên</p>
          </div>
        </div>

        <form
          className="bl-form"
          onSubmit={(event) => {
            event.preventDefault();
            void handlePreview();
          }}
        >
          <div className="bl-field bl-field-wide">
            <label htmlFor="reading-room">Phòng</label>
            <select id="reading-room" value={roomId} onChange={(event) => { setRoomId(event.target.value); setPreview(null); }}>
              <option value="">— Chọn phòng —</option>
              {rooms.map((room) => (
                <option key={room.id} value={room.id}>
                  {roomLabel(room.building, room.number)} ({room.occupied}/{room.capacity} người)
                </option>
              ))}
            </select>
          </div>
          <div className="bl-field">
            <label htmlFor="reading-month">Tháng</label>
            <input id="reading-month" type="number" min="1" max="12" value={month} onChange={(event) => setMonth(event.target.value)} />
          </div>
          <div className="bl-field">
            <label htmlFor="reading-year">Năm</label>
            <input id="reading-year" type="number" min="2000" max="2100" value={year} onChange={(event) => setYear(event.target.value)} />
          </div>
          <div className="bl-field">
            <label htmlFor="reading-electric">Chỉ số điện mới (kWh)</label>
            <input id="reading-electric" type="number" min="0" step="any" value={electric} onChange={(event) => setElectric(event.target.value)} />
            {lastReading && <small>Kỳ trước: {lastReading.electricReading}</small>}
          </div>
          <div className="bl-field">
            <label htmlFor="reading-water">Chỉ số nước mới (m³)</label>
            <input id="reading-water" type="number" min="0" step="any" value={water} onChange={(event) => setWater(event.target.value)} />
            {lastReading && <small>Kỳ trước: {lastReading.waterReading}</small>}
          </div>

          <div className="bl-actions">
            <button type="submit" className="bl-btn bl-btn-ghost" disabled={busy}>
              Tính thử
            </button>
            <button type="button" className="bl-btn bl-btn-ghost" disabled={busy} onClick={() => void handleRecord()}>
              Chỉ ghi chỉ số
            </button>
            <button type="button" className="bl-btn bl-btn-primary" disabled={busy} onClick={() => void handleGenerate()}>
              Tạo hóa đơn
            </button>
          </div>
        </form>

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

      {preview && (
        <section className="content-card table-card" aria-label="Kết quả tính thử">
          <div className="card-heading">
            <div>
              <h3>
                Tính thử {roomLabel(preview.building, preview.roomNumber)} · {periodLabel(preview.month, preview.year)}
              </h3>
              <p>
                Điện {preview.electricKwh} kWh = {money(preview.electricTotal)} · Nước {preview.waterM3} m³ ={" "}
                {money(preview.waterTotal)} · chia cho {preview.residentCount} sinh viên
              </p>
            </div>
          </div>
          {preview.alreadyInvoiced && (
            <div className="data-error" role="alert">
              Tháng này đã có hóa đơn cho phòng, không thể tạo thêm.
            </div>
          )}
          <div className="table-scroll">
            <table>
              <thead>
                <tr>
                  <th>Sinh viên</th>
                  <th>Điện</th>
                  <th>Nước</th>
                  <th>Tiền phòng</th>
                  <th>Phải trả</th>
                </tr>
              </thead>
              <tbody>
                {preview.shares.map((share) => (
                  <tr key={share.studentCode}>
                    <td>
                      <strong>{share.studentName}</strong>
                      <div className="muted-text">{share.studentCode}</div>
                    </td>
                    <td>{money(share.electricAmount)}</td>
                    <td>{money(share.waterAmount)}</td>
                    <td>{money(share.roomFee)}</td>
                    <td>
                      <strong>{money(share.totalAmount)}</strong>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </section>
      )}

      {roomId && (
        <section className="content-card table-card">
          <div className="card-heading">
            <div>
              <h3>Lịch sử chỉ số của phòng</h3>
              <p>{visibleHistory.length} lần ghi</p>
            </div>
          </div>
          {visibleHistory.length === 0 ? (
            <div className="empty-table">Phòng này chưa có chỉ số nào.</div>
          ) : (
            <div className="table-scroll">
              <table>
                <thead>
                  <tr>
                    <th>Kỳ</th>
                    <th>Điện (kWh)</th>
                    <th>Tiêu thụ điện</th>
                    <th>Nước (m³)</th>
                    <th>Tiêu thụ nước</th>
                    <th>Ghi lúc</th>
                    <th>Thao tác</th>
                  </tr>
                </thead>
                <tbody>
                  {visibleHistory.map((reading, index) => (
                    <tr key={reading.id}>
                      <td>{periodLabel(reading.month, reading.year)}</td>
                      <td>{reading.electricReading}</td>
                      <td>{reading.electricUsage}</td>
                      <td>{reading.waterReading}</td>
                      <td>{reading.waterUsage}</td>
                      <td>{formatDateTime(reading.recordedAtUtc)}</td>
                      <td>
                        {index === 0 ? (
                          <button
                            type="button"
                            className="bl-btn bl-btn-small"
                            disabled={busy}
                            onClick={() => void handleDeleteReading(reading)}
                          >
                            Xóa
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
