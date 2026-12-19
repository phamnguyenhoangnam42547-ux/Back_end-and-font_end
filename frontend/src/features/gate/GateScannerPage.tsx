import { useEffect, useRef, useState } from "react";
import { Camera, CameraOff, CheckCircle2, QrCode, XCircle } from "lucide-react";
import {
  getErrorMessage,
  scanGate,
  type GateScanResult,
} from "../../services/api";
import "../billing/billing.css";
import "../rooms/rooms.css";

interface GateScannerPanelProps {
  onScanned?: () => void;
}

interface BarcodeDetectorLike {
  detect(source: HTMLVideoElement): Promise<Array<{ rawValue: string }>>;
}

type BarcodeDetectorCtor = new (options?: { formats?: string[] }) => BarcodeDetectorLike;

/** Khu vực quét mã QR tại cổng dành cho bảo vệ / quản lý (hỗ trợ dán mã, máy quét USB và camera). */
export default function GateScannerPanel({ onScanned }: GateScannerPanelProps) {
  const [token, setToken] = useState("");
  const [scanning, setScanning] = useState(false);
  const [result, setResult] = useState<GateScanResult | null>(null);
  const [error, setError] = useState("");
  const [cameraActive, setCameraActive] = useState(false);
  const [cameraError, setCameraError] = useState("");

  const videoRef = useRef<HTMLVideoElement | null>(null);
  const streamRef = useRef<MediaStream | null>(null);
  const timerRef = useRef<number | null>(null);

  const stopCamera = () => {
    if (timerRef.current !== null) {
      window.clearInterval(timerRef.current);
      timerRef.current = null;
    }
    if (streamRef.current) {
      for (const track of streamRef.current.getTracks()) track.stop();
      streamRef.current = null;
    }
    setCameraActive(false);
  };

  useEffect(() => {
    return () => stopCamera();
  }, []);

  const submitScan = async (rawToken: string) => {
    const trimmed = rawToken.trim();
    if (!trimmed) {
      setError("Vui lòng nhập hoặc quét mã QR trước khi kiểm tra.");
      return;
    }

    setError("");
    setScanning(true);
    try {
      const scanRes = await scanGate({ token: trimmed });
      setResult(scanRes);
      onScanned?.();
    } catch (err: unknown) {
      setResult(null);
      setError(getErrorMessage(err, "Không thể xác thực mã QR."));
    } finally {
      setScanning(false);
    }
  };

  const handleSubmit = async (event: React.FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    await submitScan(token);
  };

  const startCamera = async () => {
    setCameraError("");
    const Detector = (window as unknown as { BarcodeDetector?: BarcodeDetectorCtor }).BarcodeDetector;
    if (!Detector || !navigator.mediaDevices?.getUserMedia) {
      setCameraError(
        "Trình duyệt này chưa hỗ trợ quét QR trực tiếp bằng camera. Bạn có thể dán mã token hoặc dùng máy quét USB."
      );
      return;
    }

    try {
      const stream = await navigator.mediaDevices.getUserMedia({
        video: { facingMode: "environment" },
      });
      streamRef.current = stream;
      setCameraActive(true);

      const detector = new Detector({ formats: ["qr_code"] });
      window.setTimeout(() => {
        if (videoRef.current) {
          videoRef.current.srcObject = stream;
          void videoRef.current.play();
        }
      }, 0);

      timerRef.current = window.setInterval(() => {
        const video = videoRef.current;
        if (!video || video.readyState < 2) return;
        void detector.detect(video).then((codes) => {
          const detected = codes[0]?.rawValue;
          if (detected) {
            setToken(detected);
            stopCamera();
            void submitScan(detected);
          }
        });
      }, 450);
    } catch {
      setCameraError("Không thể truy cập camera. Hãy cấp quyền camera hoặc dán mã QR thủ công.");
      stopCamera();
    }
  };

  return (
    <section className="content-card gate-scan-card">
      <div className="card-heading">
        <div>
          <h3>Quét mã QR ra vào cổng</h3>
          <p>Xác thực chữ ký HMAC và thời hạn hợp đồng; mọi lượt quét đều được ghi nhật ký</p>
        </div>
        <QrCode size={22} />
      </div>

      <form className="gate-scan-form" onSubmit={handleSubmit}>
        <div className="bl-field bl-field-wide">
          <label htmlFor="gate-qr-token">Mã QR (token)</label>
          <input
            id="gate-qr-token"
            value={token}
            onChange={(event) => setToken(event.target.value)}
            placeholder="Dán mã QR từ sinh viên hoặc quét bằng máy quét..."
            autoComplete="off"
          />
        </div>
        <button type="submit" className="bl-btn bl-btn-primary" disabled={scanning}>
          {scanning ? "Đang kiểm tra..." : "Kiểm tra QR"}
        </button>
        {!cameraActive ? (
          <button type="button" className="bl-btn bl-btn-ghost" onClick={() => void startCamera()}>
            <Camera size={16} style={{ verticalAlign: "middle", marginRight: 6 }} />
            Quét bằng camera
          </button>
        ) : (
          <button type="button" className="bl-btn bl-btn-ghost" onClick={stopCamera}>
            <CameraOff size={16} style={{ verticalAlign: "middle", marginRight: 6 }} />
            Tắt camera
          </button>
        )}
      </form>

      {cameraActive && (
        <div className="gate-camera-box">
          <video ref={videoRef} muted playsInline />
        </div>
      )}

      {cameraError && (
        <div className="data-error" role="alert" style={{ marginTop: 14 }}>
          {cameraError}
        </div>
      )}

      {error && (
        <div className="data-error" role="alert" style={{ marginTop: 14 }}>
          {error}
        </div>
      )}

      {result && (
        <div
          className={`gate-scan-result ${result.granted ? "granted" : "denied"}`}
          role="status"
          aria-live="polite"
        >
          <h4>
            {result.granted ? (
              <>
                <CheckCircle2 size={18} style={{ verticalAlign: "middle", marginRight: 8 }} />
                CHO VÀO CỔNG
              </>
            ) : (
              <>
                <XCircle size={18} style={{ verticalAlign: "middle", marginRight: 8 }} />
                TỪ CHỐI RA VÀO
              </>
            )}
          </h4>
          <p>
            <strong>Lý do:</strong> {result.reason}
          </p>
          {result.studentName && (
            <p>
              <strong>Sinh viên:</strong> {result.studentName} ({result.studentCode}) —{" "}
              <strong>Phòng:</strong> {result.room}
            </p>
          )}
        </div>
      )}
    </section>
  );
}
