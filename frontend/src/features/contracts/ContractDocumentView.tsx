import { useEffect, useState } from "react";
import { createPortal } from "react-dom";
import { getContractDocument, getErrorMessage, type ContractDocument } from "../../services/api";
import { formatDate, money } from "../billing/format";
import { durationLabel, longDate } from "./format";
import "../billing/billing.css";
import "./contracts.css";

/**
 * Logo in trên hợp đồng. Khi nhóm chốt logo: chép file vào frontend/public
 * rồi ghi đường dẫn vào đây, ví dụ "/logo.svg". Để trống thì chỉ hiện chữ DormHub.
 */
const LOGO_URL = "";

interface Props {
  contractId: string;
  onClose: () => void;
}

/** Tờ hợp đồng lưu trú: xem trên màn hình, in hoặc lưu PDF bằng chức năng in của trình duyệt. */
export default function ContractDocumentView({ contractId, onClose }: Props) {
  const [contract, setContract] = useState<ContractDocument | null>(null);
  const [error, setError] = useState("");

  useEffect(() => {
    let cancelled = false;
    getContractDocument(contractId)
      .then((data) => {
        if (!cancelled) setContract(data);
      })
      .catch((err: unknown) => {
        if (!cancelled) setError(getErrorMessage(err, "Không thể tải hợp đồng."));
      });
    return () => {
      cancelled = true;
    };
  }, [contractId]);

  // Gắn thẳng vào <body> để khi in chỉ cần ẩn phần còn lại của trang.
  return createPortal(
    <div className="ct-overlay" role="dialog" aria-modal="true" aria-label="Hợp đồng lưu trú">
      <div className="ct-toolbar">
        <button type="button" className="bl-btn bl-btn-ghost" onClick={onClose}>
          Đóng
        </button>
        <button
          type="button"
          className="bl-btn bl-btn-primary"
          disabled={!contract}
          onClick={() => window.print()}
        >
          In / Lưu PDF
        </button>
      </div>

      {error && (
        <div className="data-error" role="alert">
          {error}
        </div>
      )}
      {!contract && !error && <div className="loading-line">Đang tải hợp đồng...</div>}
      {contract && <Paper contract={contract} />}
    </div>,
    document.body
  );
}

function Paper({ contract }: { contract: ContractDocument }) {
  return (
    <article className="ct-paper">
      <header className="ct-head">
        <div className="ct-brand">
          {LOGO_URL && <img src={LOGO_URL} alt="Logo DormHub" />}
          <strong>DormHub</strong>
          <span>Ban quản lý ký túc xá</span>
        </div>
        <div className="ct-nation">
          <strong>CỘNG HÒA XÃ HỘI CHỦ NGHĨA VIỆT NAM</strong>
          <span>Độc lập - Tự do - Hạnh phúc</span>
        </div>
      </header>

      <h1>HỢP ĐỒNG LƯU TRÚ KÝ TÚC XÁ</h1>
      <p className="ct-number">Số: {contract.contractNumber}</p>

      {contract.status === "Terminated" && (
        <p className="ct-ended">
          Hợp đồng đã chấm dứt ngày {formatDate(contract.terminatedOn)}
          {contract.terminationReason && `. Lý do: ${contract.terminationReason}`}
        </p>
      )}
      {contract.status === "Expired" && (
        <p className="ct-ended">Hợp đồng đã hết hạn ngày {formatDate(contract.endDate)}</p>
      )}

      <p>Hợp đồng được lập {longDate(contract.signedOn)}, giữa hai bên:</p>

      <h2>Bên A: Ban quản lý ký túc xá DormHub</h2>

      <h2>Bên B: Sinh viên</h2>
      <dl>
        <Row label="Họ và tên" value={contract.studentName} />
        <Row label="Mã sinh viên" value={contract.studentCode} />
        <Row label="Điện thoại" value={contract.studentPhone} />
        <Row label="Email" value={contract.studentEmail} />
      </dl>

      <h2>Điều 1. Chỗ ở và giá phòng</h2>
      <dl>
        <Row label="Phòng" value={`${contract.roomNumber}, ${contract.building}`} />
        <Row label="Địa chỉ" value={contract.buildingAddress} />
        <Row label="Sức chứa" value={`${contract.roomCapacity} người`} />
        <Row label="Giá phòng khi ký" value={`${money(contract.monthlyPrice)} / người / tháng`} />
      </dl>

      <h2>Điều 2. Thời hạn hợp đồng</h2>
      <p>
        Thời hạn là{" "}
        <strong>{durationLabel(contract.durationMonths, contract.durationDays)}</strong>, từ ngày{" "}
        <strong>{formatDate(contract.startDate)}</strong> đến ngày{" "}
        <strong>{formatDate(contract.endDate)}</strong>.
      </p>

      <h2>Điều 3. Thanh toán</h2>
      <p>
        Bên B thanh toán tiền phòng, tiền điện và tiền nước hằng tháng theo hóa đơn của Bên A, trước
        hạn ghi trên hóa đơn. Tiền điện và tiền nước được chia đều cho những người đang ở trong phòng.
      </p>

      <h2>Điều 4. Gia hạn và chấm dứt</h2>
      <ol>
        <li>Bên B muốn ở tiếp phải gia hạn chậm nhất vào ngày kết thúc hợp đồng.</li>
        <li>Hợp đồng đã hết hạn không được gia hạn; Bên B nộp đơn đăng ký mới.</li>
        <li>Bên B phải trả hết các hóa đơn trước khi chấm dứt hợp đồng trước hạn.</li>
      </ol>

      <h2>Điều 5. Ra vào ký túc xá</h2>
      <p>
        Bên B dùng mã QR cá nhân để ra vào cổng. Mã QR chỉ có hiệu lực trong thời hạn hợp đồng và
        không được cho người khác sử dụng.
      </p>

      <footer className="ct-sign">
        <div>
          <strong>ĐẠI DIỆN BÊN A</strong>
          <span>(Ký, ghi rõ họ tên)</span>
        </div>
        <div>
          <strong>BÊN B</strong>
          <span>(Ký, ghi rõ họ tên)</span>
          <p>{contract.studentName}</p>
        </div>
      </footer>
    </article>
  );
}

function Row({ label, value }: { label: string; value: string | null }) {
  return (
    <div>
      <dt>{label}:</dt>
      <dd>{value || "—"}</dd>
    </div>
  );
}
