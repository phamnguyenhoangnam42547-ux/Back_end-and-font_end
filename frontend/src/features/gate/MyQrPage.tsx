import { useEffect, useState } from "react";
import { Copy, Check, Download, QrCode, RefreshCw } from "lucide-react";
import {
  getContractQrBlob,
  getErrorMessage,
  getMyQr,
  type GateAccessCode,
} from "../../services/api";
import { formatDate, formatDateTime } from "../billing/format";
import "../billing/billing.css";
import "../rooms/rooms.css";

/** Giao diện mã QR ra vào cổng dành cho sinh viên đang có hợp đồng hiệu lực. */
export default function MyQrPage() {
  const [qr, setQr] = useState<GateAccessCode | null>(null);
  const [imageUrl, setImageUrl] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState("");
  const [copied, setCopied] = useState(false);

  const loadQr = async () => {
    setLoading(true);
    setError("");
    try {
      const code = await getMyQr();
      setQr(code);
      const blob = await getContractQrBlob(code.contractId);
      const objectUrl = URL.createObjectURL(blob);
      setImageUrl((prev) => {
        if (prev) URL.revokeObjectURL(prev);
        return objectUrl;
      });
    } catch (err: unknown) {
      setQr(null);
      setError(getErrorMessage(err, "Hiện bạn chưa có mã QR hiệu lực."));
    } finally {
      setLoading(false);
    }
  };

  useEffect(() => {
    let active = true;
    let currentUrl: string | null = null;

    const run = async () => {
      setLoading(true);
      try {
        const code = await getMyQr();
        if (!active) return;
        setQr(code);
        const blob = await getContractQrBlob(code.contractId);
        if (!active) return;
        currentUrl = URL.createObjectURL(blob);
        setImageUrl(currentUrl);
        setError("");
      } catch (err: unknown) {
        if (!active) return;
        setQr(null);
        setError(getErrorMessage(err, "Hiện bạn chưa có mã QR hiệu lực."));
      } finally {
        if (active) setLoading(false);
      }
    };

    void run();
    return () => {
      active = false;
      if (currentUrl) URL.revokeObjectURL(currentUrl);
    };
  }, []);

  const handleCopyToken = async () => {
    if (!qr) return;
    try {
      await navigator.clipboard.writeText(qr.token);
      setCopied(true);
      window.setTimeout(() => setCopied(false), 2000);
    } catch {
      // Clipboard API may be unavailable in restricted environments
    }
  };

  const handleDownload = () => {
    if (!imageUrl || !qr) return;
    const anchor = document.createElement("a");
    anchor.href = imageUrl;
    anchor.download = `dormhub-qr-${qr.studentCode}.png`;
    anchor.click();
  };

  return (
    <section className="content-card table-card">
      <div className="card-heading">
        <div>
          <h3>Mã QR ra vào cổng</h3>
          <p>Mã QR tự động hết hạn theo ngày kết thúc hợp đồng ký túc xá của bạn</p>
        </div>
        <button type="button" className="bl-btn bl-btn-ghost" onClick={() => void loadQr()} disabled={loading}>
          <RefreshCw size={15} style={{ verticalAlign: "middle", marginRight: 6 }} />
          Làm mới
        </button>
      </div>

      {loading && <div className="loading-line">Đang tải mã QR của bạn...</div>}
      {error && (
        <div className="data-error" role="alert">
          {error}
        </div>
      )}

      {!loading && qr && (
        <div className="qr-grid">
          <div className="qr-image-box">
            {imageUrl ? (
              <img src={imageUrl} alt={`Mã QR của ${qr.studentCode}`} />
            ) : (
              <QrCode size={140} />
            )}
            <div className="rm-row-actions">
              <button type="button" className="bl-btn bl-btn-primary" onClick={handleDownload} disabled={!imageUrl}>
                <Download size={15} style={{ verticalAlign: "middle", marginRight: 6 }} />
                Tải mã QR
              </button>
              <button type="button" className="bl-btn bl-btn-ghost" onClick={() => void handleCopyToken()}>
                {copied ? (
                  <>
                    <Check size={15} style={{ verticalAlign: "middle", marginRight: 6 }} />
                    Đã sao chép
                  </>
                ) : (
                  <>
                    <Copy size={15} style={{ verticalAlign: "middle", marginRight: 6 }} />
                    Sao chép mã
                  </>
                )}
              </button>
            </div>
          </div>

          <div>
            <dl className="bl-lines" style={{ marginTop: 0 }}>
              <div className="bl-line">
                <dt>Sinh viên</dt>
                <dd>
                  {qr.studentName} ({qr.studentCode})
                </dd>
              </div>
              <div className="bl-line">
                <dt>Phòng lưu trú</dt>
                <dd>
                  {qr.building} - {qr.roomNumber}
                </dd>
              </div>
              <div className="bl-line">
                <dt>Thời hạn hợp đồng</dt>
                <dd>
                  {formatDate(qr.startDate)} → {formatDate(qr.endDate)}
                </dd>
              </div>
              <div className="bl-line">
                <dt>Hết hạn QR</dt>
                <dd>{formatDateTime(qr.expiresAtUtc)}</dd>
              </div>
              <div className="bl-line">
                <dt>Trạng thái mã</dt>
                <dd>
                  <span className={qr.isRevoked ? "status-pill danger" : "status-pill"}>
                    {qr.isRevoked ? "Đã vô hiệu" : "Đang hiệu lực"}
                  </span>
                </dd>
              </div>
            </dl>

            <div className="qr-token-box" aria-label="QR token">
              {qr.token}
            </div>
          </div>
        </div>
      )}
    </section>
  );
}
