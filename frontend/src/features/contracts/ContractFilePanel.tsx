import { useEffect, useRef, useState } from "react";
import { Download, Eye, Trash2, Upload } from "lucide-react";
import {
  deleteContractFile,
  getContractFileBlob,
  getContractFileMeta,
  getErrorMessage,
  uploadContractFile,
  type ContractFileInfo,
} from "../../services/api";
import { formatDateTime } from "../billing/format";
import "../billing/billing.css";
import "./contracts.css";

interface Props {
  contractId: string;
  isAdmin: boolean;
  onChanged?: () => void;
}

const MAX_BYTES = 10 * 1024 * 1024;
const ALLOWED_TYPES = new Set([
  "application/pdf",
  "image/png",
  "image/jpeg",
  "image/jpg",
  "image/webp",
]);
const ALLOWED_EXTENSIONS = new Set([".pdf", ".png", ".jpg", ".jpeg", ".webp"]);

const isAllowedContractFile = (file: File) => {
  const type = (file.type || "").toLowerCase();
  if (ALLOWED_TYPES.has(type)) return true;
  if (type === "" || type === "application/octet-stream") {
    const dot = file.name.lastIndexOf(".");
    const ext = dot >= 0 ? file.name.slice(dot).toLowerCase() : "";
    return ALLOWED_EXTENSIONS.has(ext);
  }
  return false;
};

const formatBytes = (bytes: number) => {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  return `${(bytes / (1024 * 1024)).toFixed(2)} MB`;
};

/** Quản lý tệp hợp đồng đã ký (PDF/ảnh) đính kèm theo từng hợp đồng. */
export default function ContractFilePanel({ contractId, isAdmin, onChanged }: Props) {
  const [meta, setMeta] = useState<ContractFileInfo | null>(null);
  const [settledContractId, setSettledContractId] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [message, setMessage] = useState("");
  const inputRef = useRef<HTMLInputElement | null>(null);
  const loading = settledContractId !== contractId;

  useEffect(() => {
    let cancelled = false;
    getContractFileMeta(contractId)
      .then((info) => {
        if (!cancelled) {
          setMeta(info);
          setError("");
          setMessage("");
        }
      })
      .catch((err: unknown) => {
        if (!cancelled) {
          setMeta(null);
          setMessage("");
          setError(getErrorMessage(err, "Không thể tải thông tin tệp đính kèm."));
        }
      })
      .finally(() => {
        if (!cancelled) setSettledContractId(contractId);
      });
    return () => {
      cancelled = true;
    };
  }, [contractId]);

  const handleFileSelected = async (event: React.ChangeEvent<HTMLInputElement>) => {
    const file = event.target.files?.[0];
    event.target.value = "";
    if (!file) return;

    setError("");
    setMessage("");
    if (!isAllowedContractFile(file)) {
      setError("Chỉ hỗ trợ tệp PDF, PNG, JPG hoặc WEBP.");
      return;
    }
    if (file.size > MAX_BYTES) {
      setError("Kích thước tệp không được vượt quá 10 MB.");
      return;
    }

    setBusy(true);
    try {
      const saved = await uploadContractFile(contractId, file);
      setMeta(saved);
      setMessage(`Đã tải lên bản hợp đồng ${saved.fileName} (v${saved.version}).`);
      onChanged?.();
    } catch (err) {
      setError(getErrorMessage(err, "Tải lên tệp hợp đồng thất bại."));
    } finally {
      setBusy(false);
    }
  };

  const handleOpen = async (download: boolean) => {
    if (!meta) return;
    setBusy(true);
    setError("");
    try {
      const blob = await getContractFileBlob(contractId, download);
      const url = URL.createObjectURL(blob);
      if (download) {
        const a = document.createElement("a");
        a.href = url;
        a.download = meta.fileName;
        a.click();
      } else {
        window.open(url, "_blank", "noopener,noreferrer");
      }
      window.setTimeout(() => URL.revokeObjectURL(url), 60_000);
    } catch (err) {
      setError(getErrorMessage(err, "Không thể mở tệp hợp đồng."));
    } finally {
      setBusy(false);
    }
  };

  const handleDelete = async () => {
    if (!meta) return;
    setBusy(true);
    setError("");
    setMessage("");
    try {
      await deleteContractFile(contractId);
      setMeta(null);
      setMessage("Đã xóa tệp hợp đồng đính kèm.");
      onChanged?.();
    } catch (err) {
      setError(getErrorMessage(err, "Không thể xóa tệp hợp đồng."));
    } finally {
      setBusy(false);
    }
  };

  return (
    <section className="ct-file-panel">
      <div className="ct-file-head">
        <h4>Bản hợp đồng đính kèm (PDF/ảnh đã ký)</h4>
        {isAdmin && (
          <>
            <input
              ref={inputRef}
              type="file"
              accept="application/pdf,image/png,image/jpeg,image/webp"
              hidden
              onChange={(event) => void handleFileSelected(event)}
            />
            <button
              type="button"
              className="bl-btn bl-btn-small bl-btn-primary"
              disabled={busy}
              onClick={() => inputRef.current?.click()}
            >
              <Upload size={14} style={{ verticalAlign: "middle", marginRight: 5 }} />
              {meta ? "Tải bản mới" : "Upload hợp đồng"}
            </button>
          </>
        )}
      </div>

      {loading && <small>Đang kiểm tra tệp đính kèm...</small>}
      {!loading && !meta && (
        <small className="ct-file-empty">Chưa có tệp hợp đồng scan/PDF đính kèm.</small>
      )}
      {meta && (
        <div className="ct-file-card">
          <div>
            <strong>{meta.fileName}</strong>
            <small>
              Phiên bản v{meta.version} · {formatBytes(meta.sizeBytes)} ·{" "}
              {formatDateTime(meta.uploadedAtUtc)}
              {meta.uploadedBy ? ` · ${meta.uploadedBy}` : ""}
            </small>
          </div>
          <div className="ct-file-actions">
            <button
              type="button"
              className="bl-btn bl-btn-small"
              disabled={busy}
              onClick={() => void handleOpen(false)}
            >
              <Eye size={14} style={{ verticalAlign: "middle", marginRight: 4 }} />
              Xem
            </button>
            <button
              type="button"
              className="bl-btn bl-btn-small"
              disabled={busy}
              onClick={() => void handleOpen(true)}
            >
              <Download size={14} style={{ verticalAlign: "middle", marginRight: 4 }} />
              Tải về
            </button>
            {isAdmin && (
              <button
                type="button"
                className="bl-btn bl-btn-small ct-btn-danger"
                disabled={busy}
                onClick={() => void handleDelete()}
              >
                <Trash2 size={14} style={{ verticalAlign: "middle", marginRight: 4 }} />
                Xóa
              </button>
            )}
          </div>
        </div>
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
  );
}
