import { useEffect, useState } from "react";
import { getErrorMessage, getMyContracts, type Contract } from "../../services/api";
import { formatDate, roomLabel } from "../billing/format";
import ContractDocumentView from "./ContractDocumentView";
import { contractStatusLabel } from "./format";
import "../billing/billing.css";

/** "Hợp đồng của tôi": sinh viên xem và in hợp đồng của chính mình. */
export default function MyContractsPage() {
  const [contracts, setContracts] = useState<Contract[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState("");
  const [openId, setOpenId] = useState<string | null>(null);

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
