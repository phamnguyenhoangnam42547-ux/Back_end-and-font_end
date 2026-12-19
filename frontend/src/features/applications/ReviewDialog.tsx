import { useEffect, useState } from "react";
import { createPortal } from "react-dom";
import { X } from "lucide-react";
import {
  approveApplication,
  getErrorMessage,
  getRooms,
  rejectApplication,
  type Contract,
  type DormApplication,
  type Room,
} from "../../services/api";
import { formatDate, money, roomLabel } from "../billing/format";
import { MIN_REJECT_REASON } from "./format";

interface Props {
  application: DormApplication;
  onClose: () => void;
  onDone: (message: string, contract: Contract | null) => void;
}

/** Chọn phòng để duyệt, hoặc nhập lý do để từ chối một đơn đang chờ. */
export default function ReviewDialog({ application, onClose, onDone }: Props) {
  const [rooms, setRooms] = useState<Room[]>([]);
  const [roomsVersion, setRoomsVersion] = useState(0);
  const [roomId, setRoomId] = useState("");
  const [reason, setReason] = useState("");
  const [rejecting, setRejecting] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");

  useEffect(() => {
    let cancelled = false;
    getRooms({ onlyWithVacancy: true })
      .then((data) => {
        if (!cancelled) setRooms(data);
      })
      .catch((err: unknown) => {
        if (!cancelled) setError(getErrorMessage(err, "Không thể tải danh sách phòng trống."));
      });
    return () => {
      cancelled = true;
    };
  }, [roomsVersion]);

  const run = async (action: () => Promise<void>) => {
    setBusy(true);
    setError("");
    try {
      await action();
    } catch (err) {
      setError(getErrorMessage(err, "Thao tác không thành công. Vui lòng thử lại."));
      setBusy(false);
      // Phòng có thể vừa đầy: bỏ chọn và tải lại danh sách phòng trống.
      setRoomId("");
      setRoomsVersion((value) => value + 1);
    }
  };

  const approve = () =>
    run(async () => {
      const contract = await approveApplication(application.id, roomId);
      onDone(
        `Đã duyệt đơn của ${application.studentName}, xếp vào ${roomLabel(contract.building, contract.roomNumber)}.`,
        contract
      );
    });

  const reject = () =>
    run(async () => {
      await rejectApplication(application.id, reason.trim());
      onDone(`Đã từ chối đơn của ${application.studentName}.`, null);
    });

  return createPortal(
    <div className="modal-overlay" role="presentation" onClick={onClose}>
      <div
        className="bl-modal"
        role="dialog"
        aria-modal="true"
        aria-labelledby="review-title"
        onClick={(event) => event.stopPropagation()}
      >
        <header className="bl-modal-head">
          <div>
            <h3 id="review-title">Xét duyệt đơn đăng ký</h3>
            <p>
              {application.studentName} · {application.studentCode}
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
            <dt>Thời gian ở</dt>
            <dd>
              {formatDate(application.startDate)} - {formatDate(application.endDate)}
            </dd>
          </div>
          <div className="bl-line">
            <dt>Loại phòng mong muốn</dt>
            <dd>{application.preferredRoomType ?? "Phòng nào cũng được"}</dd>
          </div>
          <div className="bl-line">
            <dt>Ghi chú</dt>
            <dd>{application.note ?? "—"}</dd>
          </div>
        </dl>

        <div className="bl-form app-review-form">
          {rejecting ? (
            <div className="bl-field bl-field-wide">
              <label htmlFor="review-reason">Lý do từ chối</label>
              <input
                id="review-reason"
                maxLength={300}
                value={reason}
                onChange={(event) => setReason(event.target.value)}
              />
              <small>Ít nhất {MIN_REJECT_REASON} ký tự. Sinh viên sẽ thấy lý do này.</small>
            </div>
          ) : (
            <div className="bl-field bl-field-wide">
              <label htmlFor="review-room">Xếp vào phòng</label>
              <select
                id="review-room"
                value={roomId}
                onChange={(event) => setRoomId(event.target.value)}
              >
                <option value="">— Chọn phòng còn chỗ —</option>
                {rooms.map((room) => (
                  <option key={room.id} value={room.id}>
                    {roomLabel(room.building, room.number)} ({room.occupied}/{room.capacity} người,{" "}
                    {money(room.monthlyPrice)})
                  </option>
                ))}
              </select>
            </div>
          )}
        </div>

        {error && (
          <div className="data-error" role="alert">
            {error}
          </div>
        )}

        <footer className="bl-modal-foot">
          <button
            type="button"
            className="bl-btn bl-btn-ghost"
            disabled={busy}
            onClick={() => {
              setError("");
              setRejecting(!rejecting);
            }}
          >
            {rejecting ? "Quay lại" : "Từ chối đơn"}
          </button>
          {rejecting ? (
            <button
              type="button"
              className="bl-btn bl-btn-primary"
              disabled={busy || reason.trim().length < MIN_REJECT_REASON}
              onClick={() => void reject()}
            >
              Xác nhận từ chối
            </button>
          ) : (
            <button
              type="button"
              className="bl-btn bl-btn-primary"
              disabled={busy || !roomId}
              onClick={() => void approve()}
            >
              Duyệt và tạo hợp đồng
            </button>
          )}
        </footer>
      </div>
    </div>,
    document.body
  );
}
