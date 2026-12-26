import { useEffect, useState } from "react";
import { createPortal } from "react-dom";
import { X } from "lucide-react";
import {
  getContractTemplate,
  getContractTemplateVersions,
  getErrorMessage,
  updateContractTemplate,
  type ContractTemplate,
} from "../../services/api";
import { formatDateTime } from "../billing/format";
import "../billing/billing.css";
import "./contracts.css";

interface Props {
  onClose: () => void;
}

/** Modal cho Admin chỉnh sửa mẫu hợp đồng chung và xem lịch sử các phiên bản. */
export default function ContractTemplateModal({ onClose }: Props) {
  const [title, setTitle] = useState("");
  const [partyAName, setPartyAName] = useState("");
  const [paymentTerms, setPaymentTerms] = useState("");
  const [renewalTerms, setRenewalTerms] = useState("");
  const [gateTerms, setGateTerms] = useState("");
  const [additionalTerms, setAdditionalTerms] = useState("");
  const [currentVersion, setCurrentVersion] = useState(0);
  const [versions, setVersions] = useState<ContractTemplate[]>([]);
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState("");
  const [message, setMessage] = useState("");

  const applyTemplate = (tpl: ContractTemplate) => {
    setTitle(tpl.title);
    setPartyAName(tpl.partyAName);
    setPaymentTerms(tpl.paymentTerms);
    setRenewalTerms(tpl.renewalAndTerminationTerms);
    setGateTerms(tpl.gateAccessTerms);
    setAdditionalTerms(tpl.additionalTerms ?? "");
    setCurrentVersion(tpl.version);
  };

  useEffect(() => {
    let cancelled = false;
    Promise.all([getContractTemplate(), getContractTemplateVersions()])
      .then(([latest, list]) => {
        if (cancelled) return;
        applyTemplate(latest);
        setVersions(list);
      })
      .catch((err: unknown) => {
        if (!cancelled) setError(getErrorMessage(err, "Không thể tải mẫu hợp đồng."));
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, []);

  const handleSave = async (event: React.FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    setSaving(true);
    setError("");
    setMessage("");
    try {
      const saved = await updateContractTemplate({
        title: title.trim(),
        partyAName: partyAName.trim(),
        paymentTerms: paymentTerms.trim(),
        renewalAndTerminationTerms: renewalTerms.trim(),
        gateAccessTerms: gateTerms.trim(),
        additionalTerms: additionalTerms.trim() || null,
      });
      applyTemplate(saved);
      setVersions((prev) => [saved, ...prev]);
      setMessage(`Đã lưu mẫu hợp đồng phiên bản v${saved.version}.`);
    } catch (err) {
      setError(getErrorMessage(err, "Không thể lưu mẫu hợp đồng."));
    } finally {
      setSaving(false);
    }
  };

  return createPortal(
    <div className="modal-overlay" role="presentation" onClick={onClose}>
      <div
        className="bl-modal ct-template-modal"
        role="dialog"
        aria-modal="true"
        aria-labelledby="ct-template-title"
        onClick={(event) => event.stopPropagation()}
      >
        <header className="bl-modal-head">
          <div>
            <h3 id="ct-template-title">Chỉnh sửa mẫu hợp đồng</h3>
            <p>
              {currentVersion > 0
                ? `Đang dùng phiên bản v${currentVersion}`
                : "Đang dùng mẫu mặc định của hệ thống"}
            </p>
          </div>
          <button type="button" className="bl-icon-btn" aria-label="Đóng" onClick={onClose}>
            <X size={18} />
          </button>
        </header>

        {loading ? (
          <div className="loading-line">Đang tải mẫu hợp đồng...</div>
        ) : (
          <form className="ct-template-form" onSubmit={handleSave}>
            <div className="ct-placeholders">
              Biến tự động hỗ trợ: <code>{"{{studentName}}"}</code>, <code>{"{{studentCode}}"}</code>,{" "}
              <code>{"{{roomNumber}}"}</code>, <code>{"{{building}}"}</code>,{" "}
              <code>{"{{monthlyPrice}}"}</code>, <code>{"{{startDate}}"}</code>,{" "}
              <code>{"{{endDate}}"}</code>, <code>{"{{contractNumber}}"}</code>
            </div>

            <div className="bl-field">
              <label htmlFor="tpl-title">Tiêu đề hợp đồng</label>
              <input
                id="tpl-title"
                maxLength={200}
                required
                value={title}
                onChange={(event) => setTitle(event.target.value)}
              />
            </div>

            <div className="bl-field">
              <label htmlFor="tpl-partya">Tên Bên A (ban quản lý)</label>
              <input
                id="tpl-partya"
                maxLength={200}
                required
                value={partyAName}
                onChange={(event) => setPartyAName(event.target.value)}
              />
            </div>

            <div className="bl-field">
              <label htmlFor="tpl-payment">Điều 3. Thanh toán</label>
              <textarea
                id="tpl-payment"
                rows={3}
                maxLength={3000}
                required
                value={paymentTerms}
                onChange={(event) => setPaymentTerms(event.target.value)}
              />
            </div>

            <div className="bl-field">
              <label htmlFor="tpl-renewal">Điều 4. Gia hạn và chấm dứt (mỗi dòng là 1 mục)</label>
              <textarea
                id="tpl-renewal"
                rows={4}
                maxLength={3000}
                required
                value={renewalTerms}
                onChange={(event) => setRenewalTerms(event.target.value)}
              />
            </div>

            <div className="bl-field">
              <label htmlFor="tpl-gate">Điều 5. Ra vào ký túc xá</label>
              <textarea
                id="tpl-gate"
                rows={3}
                maxLength={3000}
                required
                value={gateTerms}
                onChange={(event) => setGateTerms(event.target.value)}
              />
            </div>

            <div className="bl-field">
              <label htmlFor="tpl-extra">Điều 6. Điều khoản bổ sung (không bắt buộc)</label>
              <textarea
                id="tpl-extra"
                rows={3}
                maxLength={3000}
                value={additionalTerms}
                onChange={(event) => setAdditionalTerms(event.target.value)}
              />
            </div>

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

            <footer className="bl-modal-foot">
              <button type="button" className="bl-btn bl-btn-ghost" onClick={onClose}>
                Đóng
              </button>
              <button type="submit" className="bl-btn bl-btn-primary" disabled={saving}>
                {saving ? "Đang lưu..." : "Lưu phiên bản mới"}
              </button>
            </footer>
          </form>
        )}

        {versions.length > 0 && (
          <section className="ct-template-versions">
            <h4>Lịch sử phiên bản</h4>
            <ul>
              {versions.map((item) => (
                <li key={item.id}>
                  <div>
                    <strong>v{item.version}</strong> — {item.title}
                    <small>
                      {formatDateTime(item.updatedAtUtc)} · {item.updatedBy ?? "Hệ thống"}
                    </small>
                  </div>
                  <button
                    type="button"
                    className="bl-btn bl-btn-small"
                    onClick={() => applyTemplate(item)}
                  >
                    Nạp lại
                  </button>
                </li>
              ))}
            </ul>
          </section>
        )}
      </div>
    </div>,
    document.body
  );
}
