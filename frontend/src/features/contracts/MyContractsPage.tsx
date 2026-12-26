import { useEffect, useState } from "react";
import {
  getErrorMessage,
  getMyContracts,
  studentConfirmContract,
  studentRejectContract,
  type Contract,
} from "../../services/api";
import { formatDate, roomLabel } from "../billing/format";
import ContractDocumentView from "./ContractDocumentView";
import { contractStatusLabel } from "./format";
import "../billing/billing.css";

/** "Hợp đồng của tôi": sinh viên xem, in, và đồng ý hoặc từ chối hợp đồng đang chờ mình. */
export default function MyContractsPage() {
  const [contracts, setContracts] = useState<Contract[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState("");
  const [openId, setOpenId] = useState<string | null>(null);
  const [rejectingId, setRejectingId] = useState<string | null>(null);
  const [rejectReason, setRejectReason] = useState("");
  const [busyId, setBusyId] = useState<string | null>(null);
  const [actionError, setActionError] = useState("");
  const [actionMessage, setActionMessage] = useState("");

  const replaceContract = (updated: Contract) =>
    setContracts((items) => items.map((item) => (item.id === updated.id ? updated : item)));

  const runAction = async (id: string, action: () => Promise<Contract>, success: string) => {
    setBusyId(id);
    setActionError("");
    setActionMessage("");
    try {
      const updated = await action();
      replaceContract(updated);
      setRejectingId(null);
      setRejectReason("");
      setActionMessage(success);
    } catch (err) {
      setActionError(getErrorMessage(err, "Thao tác không thành công. Vui lòng thử lại."));
    } finally {
      setBusyId(null);
    }
  };

  useEffect(() => {
    let cancelled = false;
    getMyContracts()
      .then((data) => {
        if (!cancelled) setContracts(data);
      })
      .catch((err: unknown) => {
        if (!cancelled) setError(getErrorMessage(err, "Không thể tải hợp đồng của bạn."));
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, []);

  return (
    <section className="content-card table-card">
      <div className="card-heading">
        <div>
          <h3>Hợp đồng của tôi</h3>
          <p>Xem và in hợp đồng lưu trú</p>
        </div>
      </div>

      {error && (
        <div className="data-error" role="alert">
          {error}
        </div>
      )}
      {actionError && (
        <div className="data-error" role="alert">
          {actionError}
        </div>
      )}
      {actionMessage && (
        <div className="bl-success" role="status">
          {actionMessage}
        </div>
      )}
      {loading && <div className="loading-line">Đang tải hợp đồng...</div>}
      {!loading && !error && contracts.length === 0 && (
        <div className="empty-table">Bạn chưa có hợp đồng nào.</div>
      )}

      {contracts.length > 0 && (
        <div className="table-scroll">
          <table>
            <thead>
              <tr>
                <th>Số hợp đồng</th>
                <th>Phòng</th>
                <th>Từ ngày</th>
                <th>Đến ngày</th>
                <th>Trạng thái</th>
                <th>Thao tác</th>
              </tr>
            </thead>
            <tbody>
              {contracts.map((contract) => (
                <tr key={contract.id}>
                  <td>
                    <strong>{contract.contractNumber}</strong>
                  </td>
                  <td>{roomLabel(contract.building, contract.roomNumber)}</td>
                  <td>{formatDate(contract.startDate)}</td>
                  <td>{formatDate(contract.endDate)}</td>
                  <td>
                    <span className="status-pill">{contractStatusLabel(contract.status)}</span>
                  </td>
                  <td>
                    <button
                      type="button"
                      className="bl-btn bl-btn-small"
                      aria-label={`Xem hợp đồng ${contract.contractNumber}`}
                      onClick={() => setOpenId(contract.id)}
                    >
                      Xem
                    </button>
                    {contract.status === "PendingStudentConfirmation" && rejectingId !== contract.id && (
                      <>
                        <button
                          type="button"
                          className="bl-btn bl-btn-small bl-btn-primary"
                          disabled={busyId === contract.id}
                          onClick={() =>
                            void runAction(
                              contract.id,
                              () => studentConfirmContract(contract.id),
                              "Bạn đã đồng ý hợp đồng. Hợp đồng đang có hiệu lực."
                            )
                          }
                        >
                          Đồng ý
                        </button>
                        <button
                          type="button"
                          className="bl-btn bl-btn-small"
                          disabled={busyId === contract.id}
                          onClick={() => {
                            setRejectingId(contract.id);
                            setRejectReason("");
                            setActionError("");
                          }}
                        >
                          Từ chối
                        </button>
                      </>
                    )}
                    {rejectingId === contract.id && (
                      <div className="bl-form">
                        <label htmlFor={`reject-reason-${contract.id}`}>Lý do từ chối (không bắt buộc)</label>
                        <input
                          id={`reject-reason-${contract.id}`}
                          maxLength={300}
                          value={rejectReason}
                          onChange={(event) => setRejectReason(event.target.value)}
                        />
                        <div className="bl-actions">
                          <button
                            type="button"
                            className="bl-btn bl-btn-ghost bl-btn-small"
                            disabled={busyId === contract.id}
                            onClick={() => setRejectingId(null)}
                          >
                            Quay lại
                          </button>
                          <button
                            type="button"
                            className="bl-btn bl-btn-primary bl-btn-small"
                            disabled={busyId === contract.id}
                            onClick={() =>
                              void runAction(
                                contract.id,
                                () => studentRejectContract(contract.id, rejectReason.trim() || undefined),
                                "Bạn đã từ chối hợp đồng. Chỗ ở đã được giải phóng."
                              )
                            }
                          >
                            Xác nhận từ chối
                          </button>
                        </div>
                      </div>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      {openId && <ContractDocumentView contractId={openId} onClose={() => setOpenId(null)} />}
    </section>
  );
}
