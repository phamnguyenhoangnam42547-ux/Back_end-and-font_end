import { useEffect, useState, type ReactNode } from "react";
import { BedDouble, UserRound, Wallet, TriangleAlert } from "lucide-react";
import { getDashboard, getErrorMessage, type Dashboard } from "../../services/api";
import RevenueChart from "./RevenueChart";
import { money } from "./format";
import "./billing.css";

function Tile({ title, value, note, icon }: { title: string; value: string; note: string; icon: ReactNode }) {
  return (
    <section className="stat-card">
      <div className="stat-top">
        <span>{title}</span>
        <div className="stat-icon">{icon}</div>
      </div>
      <strong className="bl-tile-value">{value}</strong>
      <p>{note}</p>
    </section>
  );
}

/** Dashboard quản trị: phòng trống, sinh viên, doanh thu và hóa đơn chưa thu. */
export default function DashboardPage() {
  const [year, setYear] = useState(() => String(new Date().getFullYear()));
  const [data, setData] = useState<Dashboard | null>(null);
  const [settledYear, setSettledYear] = useState<string | null>(null);
  const [error, setError] = useState("");
  const loading = settledYear !== year;

  useEffect(() => {
    let cancelled = false;
    const parsed = Number(year);
    getDashboard(Number.isInteger(parsed) && parsed >= 2000 ? parsed : undefined)
      .then((result) => {
        if (!cancelled) {
          setData(result);
          setError("");
        }
      })
      .catch((err: unknown) => {
        if (!cancelled) setError(getErrorMessage(err, "Không thể tải số liệu thống kê."));
      })
      .finally(() => {
        if (!cancelled) setSettledYear(year);
      });
    return () => {
      cancelled = true;
    };
  }, [year]);

  return (
    <>
      {error && (
        <div className="data-error" role="alert">
          {error}
        </div>
      )}
      {loading && !data && <div className="loading-line">Đang tải thống kê...</div>}

      {data && (
        <>
          <div className="stats-grid">
            <Tile
              title="Phòng còn chỗ"
              value={`${data.vacantRooms}/${data.totalRooms}`}
              note={`${data.occupiedBeds}/${data.totalBeds} giường đã có người`}
              icon={<BedDouble size={23} />}
            />
            <Tile
              title="Sinh viên"
              value={data.studentCount.toLocaleString("vi-VN")}
              note={`${data.activeContracts} hợp đồng đang hiệu lực`}
              icon={<UserRound size={23} />}
            />
            <Tile
              title="Doanh thu đã thu"
              value={money(data.totalRevenue)}
              note={`Năm ${data.year}: ${money(data.yearRevenue)}`}
              icon={<Wallet size={23} />}
            />
            <Tile
              title="Chưa thu"
              value={money(data.unpaidAmount)}
              note={`${data.unpaidInvoices} hóa đơn, ${data.overdueInvoices} quá hạn`}
              icon={<TriangleAlert size={23} />}
            />
          </div>

          <section className="content-card" style={{ marginTop: 20 }}>
            <div className="card-heading">
              <div>
                <h3>Doanh thu theo tháng</h3>
                <p>So sánh số tiền đã lập hóa đơn và đã thu</p>
              </div>
              <div className="bl-field bl-field-inline">
                <label htmlFor="dashboard-year">Năm</label>
                <input
                  id="dashboard-year"
                  type="number"
                  min="2000"
                  max="2100"
                  value={year}
                  onChange={(event) => setYear(event.target.value)}
                />
              </div>
            </div>
            <RevenueChart data={data.monthly} />
          </section>
        </>
      )}
    </>
  );
}
