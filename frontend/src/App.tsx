
import { useCallback, useEffect, useState } from "react";
import { createPortal } from "react-dom";
import {
  LayoutDashboard, Building2, Users, FileText, Receipt,
  DoorOpen, LogOut, Menu, X, RefreshCw, QrCode, Landmark,
  BedDouble, ClipboardList, UserRound, FileCheck, Wallet, Zap, ChartColumn
} from "lucide-react";

import {
  UNAUTHORIZED_EVENT,
  login,
  logout,
  getRooms,
  getStudents,
  getContracts,
  getContract,
  getInvoices,
  type LoginResponse,
  type Room,
  type Student,
  type Contract,
  type Invoice
} from "./services/api";

import InvoicesPage from "./features/billing/InvoicesPage";
import MyInvoicesPage from "./features/billing/MyInvoicesPage";
import ReadingsPage from "./features/billing/ReadingsPage";
import DashboardPage from "./features/billing/DashboardPage";
import GateLogsPage from "./features/billing/GateLogsPage";
import BuildingsPage from "./features/rooms/BuildingsPage";
import RoomsPage from "./features/rooms/RoomsPage";
import StudentsPage from "./features/students/StudentsPage";
import MyQrPage from "./features/gate/MyQrPage";
import GateScannerPanel from "./features/gate/GateScannerPage";

import ApplicationsPage from "./features/applications/ApplicationsPage";
import MyApplicationsPage from "./features/applications/MyApplicationsPage";
import ContractActions from "./features/contracts/ContractActions";
import { contractStatusLabel } from "./features/contracts/format";
import { invoiceStatusClass, invoiceStatusLabel } from "./features/billing/format";
import ContractHistory from "./features/contracts/ContractHistory";
import ContractDocumentView from "./features/contracts/ContractDocumentView";
import ContractFilePanel from "./features/contracts/ContractFilePanel";
import ContractTemplateModal from "./features/contracts/ContractTemplateModal";
import MyContractsPage from "./features/contracts/MyContractsPage";

import "./App.css";

type Page =
  | "overview"
  | "buildings"
  | "rooms"
  | "students"
  | "applications"
  | "my-applications"
  | "contracts"
  | "my-contracts"
  | "invoices"
  | "readings"
  | "dashboard"
  | "my-invoices"
  | "my-qr"
  | "gate";

const menuItems = [
  { id: "overview", label: "Tổng quan", icon: LayoutDashboard },
  { id: "buildings", label: "Tòa nhà", icon: Landmark },
  { id: "rooms", label: "Quản lý phòng", icon: Building2 },
  { id: "students", label: "Sinh viên", icon: Users },
  { id: "applications", label: "Đơn đăng ký", icon: ClipboardList },
  { id: "my-applications", label: "Đơn đăng ký của tôi", icon: ClipboardList },
  { id: "contracts", label: "Hợp đồng", icon: FileText },
  { id: "my-contracts", label: "Hợp đồng của tôi", icon: FileText },
  { id: "invoices", label: "Hóa đơn", icon: Receipt },
  { id: "readings", label: "Điện nước", icon: Zap },
  { id: "dashboard", label: "Thống kê", icon: ChartColumn },
  { id: "my-invoices", label: "Hóa đơn của tôi", icon: Receipt },
  { id: "my-qr", label: "Mã QR của tôi", icon: QrCode },
  { id: "gate", label: "Kiểm soát cổng", icon: DoorOpen },
] as const;

const money = (value: number) =>
  new Intl.NumberFormat("vi-VN", {
    style: "currency",
    currency: "VND",
    maximumFractionDigits: 0,
  }).format(value);

const displayStatus = (status: string | number) =>
  contractStatusLabel(String(status));

const displayRoomStatus = (status: string) =>
  status === "Maintenance" ? "Đang bảo trì" : status === "Available" ? "Đang mở" : status;

function App() {
  const [username, setUsername] = useState("");
  const [password, setPassword] = useState("");
  const [loadingLogin, setLoadingLogin] = useState(false);
  const [error, setError] = useState("");

  const [account, setAccount] = useState<LoginResponse | null>(() => {
    const token = localStorage.getItem("dormhub_token");
    const role = localStorage.getItem("dormhub_role");

    return token && role
      ? { accessToken: token, expiresAtUtc: "", role, studentId: null }
      : null;
  });

  const [page, setPage] = useState<Page>(() =>
    localStorage.getItem("dormhub_role") === "Student" ? "my-invoices" : "overview"
  );
  const [mobileMenu, setMobileMenu] = useState(false);

  const [rooms, setRooms] = useState<Room[]>([]);
  const [students, setStudents] = useState<Student[]>([]);
  const [contracts, setContracts] = useState<Contract[]>([]);
  const [selectedContract, setSelectedContract] = useState<Contract | null>(null);
  const [contractDetailLoading, setContractDetailLoading] = useState(false);
  const [documentId, setDocumentId] = useState<string | null>(null);
  const [templateModalOpen, setTemplateModalOpen] = useState(false);
  const [historyVersion, setHistoryVersion] = useState(0);
  const [contractActionError, setContractActionError] = useState("");
  const [invoices, setInvoices] = useState<Invoice[]>([]);

  const [loadingData, setLoadingData] = useState(false);
  const [dataError, setDataError] = useState("");
  const [gateLogVersion, setGateLogVersion] = useState(0);

  const isStudent = account?.role === "Student";
  const isAdmin = account?.role === "Admin";

  const loadData = useCallback(async () => {
    if (isStudent) return;
    setLoadingData(true);
    setDataError("");

    const results = await Promise.allSettled([
      getRooms(),
      getStudents(),
      getContracts(),
      getInvoices(),
    ]);

    if (results[0].status === "fulfilled") {
      setRooms(results[0].value);
    }

    if (results[1].status === "fulfilled") {
      setStudents(results[1].value);
    }

    if (results[2].status === "fulfilled") {
      setContracts(results[2].value);
    }

    if (results[3].status === "fulfilled") {
      setInvoices(results[3].value);
    }

    if (results.every((item) => item.status === "rejected")) {
      setDataError(
        "Không thể tải dữ liệu. Vui lòng kiểm tra kết nối API và đăng nhập."
      );
    }

    setLoadingData(false);
  }, [isStudent]);

  const clearSessionState = useCallback(() => {
    setRooms([]);
    setStudents([]);
    setContracts([]);
    setInvoices([]);
    setSelectedContract(null);
    setDocumentId(null);
    setTemplateModalOpen(false);
    setHistoryVersion(0);
    setDataError("");
    setContractActionError("");
    setContractDetailLoading(false);
    setMobileMenu(false);
  }, []);

  // Token hết hạn: đăng xuất và báo người dùng đăng nhập lại.
  useEffect(() => {
    const onUnauthorized = () => {
      logout();
      clearSessionState();
      setAccount(null);
      setPage("overview");
      setPassword("");
      setError("Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.");
    };
    window.addEventListener(UNAUTHORIZED_EVENT, onUnauthorized);
    return () => window.removeEventListener(UNAUTHORIZED_EVENT, onUnauthorized);
  }, [clearSessionState]);

  useEffect(() => {
    if (!account || isStudent) return;
    let cancelled = false;
    Promise.allSettled([
      getRooms(),
      getStudents(),
      getContracts(),
      getInvoices(),
    ]).then((results) => {
      if (cancelled) return;
      if (results[0].status === "fulfilled") setRooms(results[0].value);
      if (results[1].status === "fulfilled") setStudents(results[1].value);
      if (results[2].status === "fulfilled") setContracts(results[2].value);
      if (results[3].status === "fulfilled") setInvoices(results[3].value);
      if (results.every((item) => item.status === "rejected")) {
        setDataError(
          "Không thể tải dữ liệu. Vui lòng kiểm tra kết nối API và đăng nhập."
        );
      } else {
        setDataError("");
      }
    });
    return () => {
      cancelled = true;
    };
  }, [account, isStudent]);

  const handleLogin = async (event: React.FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    setError("");

    if (!username.trim() || !password) {
      setError("Vui lòng nhập đầy đủ tên đăng nhập và mật khẩu.");
      return;
    }

    try {
      setLoadingLogin(true);
      const result = await login(username.trim(), password);
      setAccount(result);
      setPage(result.role === "Student" ? "my-invoices" : "overview");
      setPassword("");
    } catch {
      setError("Đăng nhập thất bại. Vui lòng kiểm tra tài khoản, mật khẩu và kết nối API.");
    } finally {
      setLoadingLogin(false);
    }
  };

  const handleLogout = () => {
    logout();
    clearSessionState();
    setAccount(null);
    setPage("overview");
    setUsername("");
    setPassword("");
    setError("");
  };
  const handleViewContract = async (id: string) => {
  setContractDetailLoading(true);
  setContractActionError("");

  try {
    const contract = await getContract(id);
    setSelectedContract(contract);
  } catch {
    setContractActionError("Không thể tải thông tin hợp đồng.");
  } finally {
    setContractDetailLoading(false);
  }
};

  if (!account) {
    return (
      <div className="login-page">
        <section className="login-intro">
          <div className="login-brand">
            <Building2 size={32} />
            <span>DormHub</span>
          </div>

          <div className="login-intro-content">
            <span className="eyebrow">SMART DORMITORY MANAGEMENT</span>
            <h1>Quản lý ký túc xá thông minh và dễ dàng.</h1>
            <p>
              Nền tảng tập trung quản lý sinh viên, phòng ở,
              hợp đồng và hóa đơn trong cùng một hệ thống.
            </p>
          </div>

          <p className="login-footer">© 2026 DormHub Management System</p>
        </section>

        <section className="login-panel">
          <form className="login-card" onSubmit={handleLogin}>
            <div className="login-card-icon">
              <Building2 size={30} />
            </div>

            <h2>Chào mừng trở lại!</h2>
            <p>Đăng nhập để tiếp tục sử dụng DormHub.</p>

            <label htmlFor="username">Tên đăng nhập</label>
            <input
              id="username"
              value={username}
              onChange={(event) => setUsername(event.target.value)}
              placeholder="Nhập tên đăng nhập"
              autoComplete="username"
            />

            <label htmlFor="password">Mật khẩu</label>
            <input
              id="password"
              type="password"
              value={password}
              onChange={(event) => setPassword(event.target.value)}
              placeholder="Nhập mật khẩu"
              autoComplete="current-password"
            />

            {error && <div className="login-error">{error}</div>}

            <button className="login-submit" disabled={loadingLogin}>
              {loadingLogin ? "Đang đăng nhập..." : "Đăng nhập"}
            </button>

            <div className="login-note">
              Đăng nhập bảo mật bằng JWT
            </div>
          </form>
        </section>
      </div>
    );
  }

  const totalCapacity = rooms.reduce(
    (sum, room) => sum + room.capacity,
    0
  );

  const totalOccupied = rooms.reduce(
    (sum, room) => sum + room.occupied,
    0
  );

  const occupancy = totalCapacity > 0
    ? Math.round((totalOccupied / totalCapacity) * 100)
    : 0;

  const pageTitle =
    menuItems.find((item) => item.id === page)?.label ?? "Tổng quan";

  // Sinh viên chỉ thấy đơn đăng ký, hợp đồng, hóa đơn và mã QR của mình; nhân viên thấy các trang quản lý.
  const studentPages = new Set<string>(["my-invoices", "my-contracts", "my-applications", "my-qr"]);
  const visibleMenu = menuItems.filter((item) =>
    isStudent ? studentPages.has(item.id) : !studentPages.has(item.id)
  );

  return (
    <div className="app-shell">
      {mobileMenu && (
        <button
          className="mobile-overlay"
          onClick={() => setMobileMenu(false)}
          aria-label="Đóng menu"
        />
      )}

      <aside className={`sidebar ${mobileMenu ? "sidebar-open" : ""}`}>
        <div className="sidebar-brand">
          <div className="sidebar-brand-icon">
            <Building2 size={25} />
          </div>
          <span>Dorm<span>Hub</span></span>
          <button
            className="mobile-close"
            onClick={() => setMobileMenu(false)}
            aria-label="Đóng menu"
          >
            <X size={20} />
          </button>
        </div>

        <div className="sidebar-label">MENU CHÍNH</div>

        <nav className="sidebar-nav">
          {visibleMenu.map((item) => {
            const Icon = item.icon;

            return (
              <button
                key={item.id}
                className={`nav-item ${page === item.id ? "nav-active" : ""}`}
                onClick={() => {
                  setPage(item.id);
                  setMobileMenu(false);
                }}
              >
                <Icon size={19} />
                <span>{item.label}</span>
              </button>
            );
          })}
        </nav>

        <div className="sidebar-bottom">
          <div className="admin-profile">
            <div className="admin-avatar">{account.role[0] ?? "U"}</div>
            <div>
              <strong>
                {account.role === "Student"
                  ? "Sinh viên"
                  : account.role === "Manager"
                  ? "Quản lý"
                  : "Administrator"}
              </strong>
              <span>{account.role}</span>
            </div>
          </div>

          <button className="sidebar-logout" onClick={handleLogout}>
            <LogOut size={18} />
            Đăng xuất
          </button>
        </div>
      </aside>

      <main className="main-area">
        <header className="main-header">
          <div className="header-left">
            <button
              className="mobile-menu-button"
              onClick={() => setMobileMenu(true)}
              aria-label="Mở menu"
            >
              <Menu size={23} />
            </button>
            <div>
              <h1>{pageTitle}</h1>
              <p>DORMHUB MANAGEMENT SYSTEM</p>
            </div>
          </div>

          <div className="header-actions">
            {!isStudent && (
              <button
                className="refresh-button"
                onClick={() => void loadData()}
                disabled={loadingData}
                aria-label="Làm mới"
                title="Làm mới"
              >
                <RefreshCw size={17} className={loadingData ? "spinning" : ""} />
              </button>
            )}
            <div className="header-avatar">{account.role[0] ?? "U"}</div>
          </div>
        </header>

        <div className="page-content">
          {dataError && (
            <div className="data-error">{dataError}</div>
          )}

          {loadingData && (
            <div className="loading-line">Đang tải dữ liệu từ máy chủ...</div>
          )}

          {page === "overview" && (
            <>
              <div className="welcome-banner">
                <div>
                  <span>TRUNG TÂM ĐIỀU HÀNH</span>
                  <h2>Xin chào, {account.role === "Admin" ? "Admin" : "Quản lý"}!</h2>
                  <p>Chào mừng bạn đến với hệ thống quản lý ký túc xá DormHub.</p>
                </div>
                <Building2 size={76} />
              </div>

              <div className="stats-grid">
                <StatCard
                  title="Tổng số phòng"
                  value={rooms.length}
                  note={`${totalOccupied}/${totalCapacity} chỗ đã sử dụng`}
                  icon={<BedDouble size={23} />}
                />
                <StatCard
                  title="Sinh viên"
                  value={students.length}
                  note="Tài khoản sinh viên"
                  icon={<UserRound size={23} />}
                />
                <StatCard
                  title="Hợp đồng"
                  value={contracts.length}
                  note="Tổng hợp đồng"
                  icon={<FileCheck size={23} />}
                />
                <StatCard
                  title="Hóa đơn"
                  value={invoices.length}
                  note="Tổng hóa đơn"
                  icon={<Wallet size={23} />}
                />
              </div>

              <div className="dashboard-grid">
                <section className="content-card occupancy-card">
                  <div className="card-heading">
                    <div>
                      <h3>Tình trạng sử dụng phòng</h3>
                      <p>Tổng quan sức chứa hiện tại</p>
                    </div>
                    <Building2 size={21} />
                  </div>

                  <div className="occupancy-number">{occupancy}%</div>
                  <div className="progress-track">
                    <div
                      className="progress-value"
                      style={{ width: `${occupancy}%` }}
                    />
                  </div>

                  <div className="occupancy-details">
                    <span>Đang sử dụng: <strong>{totalOccupied}</strong></span>
                    <span>Còn trống: <strong>{Math.max(0, totalCapacity - totalOccupied)}</strong></span>
                  </div>
                </section>

                <section className="content-card">
                  <div className="card-heading">
                    <div>
                      <h3>Tổng quan tài chính</h3>
                      <p>Tổng giá trị hóa đơn hiện có</p>
                    </div>
                    <Wallet size={21} />
                  </div>
                  <div className="finance-number">
                    {money(invoices.reduce((sum, invoice) => sum + invoice.totalAmount, 0))}
                  </div>
                  <p className="muted-text">
                    Dữ liệu được lấy từ API hóa đơn
                  </p>
                </section>
              </div>

              <section className="content-card table-card">
                <div className="card-heading">
                  <div>
                    <h3>Danh sách phòng</h3>
                    <p>Dữ liệu phòng từ hệ thống</p>
                  </div>
                  <button className="text-action" onClick={() => setPage("rooms")}>
                    Xem tất cả
                  </button>
                </div>
                <RoomTable rooms={rooms.slice(0, 5)} />
              </section>

              <section className="content-card table-card">
                <div className="card-heading">
                  <div>
                    <h3>Hóa đơn gần đây</h3>
                    <p>Danh sách hóa đơn mới nhất</p>
                  </div>
                  <button className="text-action" onClick={() => setPage("invoices")}>
                    Xem tất cả
                  </button>
                </div>
                <InvoiceTable invoices={invoices.slice(0, 5)} />
              </section>
            </>
          )}

          {page === "buildings" && (
            <BuildingsPage isAdmin={isAdmin} onChanged={() => void loadData()} />
          )}

          {page === "rooms" && (
            <RoomsPage isAdmin={isAdmin} onChanged={() => void loadData()} />
          )}

          {page === "students" && (
            <StudentsPage onChanged={() => void loadData()} />
          )}

          {page === "contracts" && (
            <section className="content-card table-card">
              <div className="card-heading">
                <div>
                  <h3>Quản lý hợp đồng</h3>
                  <p>{contracts.length} hợp đồng trong hệ thống</p>
                </div>
                {isAdmin && (
                  <button
                    type="button"
                    className="bl-btn bl-btn-primary"
                    onClick={() => setTemplateModalOpen(true)}
                  >
                    Chỉnh sửa mẫu hợp đồng
                  </button>
                )}
              </div>
                     <ContractTable
                contracts={contracts}
                onView={handleViewContract}
              />
              {contractDetailLoading && (
  <p className="loading-line">Đang tải chi tiết hợp đồng...</p>
)}

{contractActionError && (
  <p className="data-error">{contractActionError}</p>
)}

{selectedContract && createPortal(
  <div className="modal-overlay">
    <div className="contract-modal">
      <div className="card-heading">
        <div>
          <h3>Chi tiết hợp đồng</h3>
          <p>Số {selectedContract.contractNumber ?? "—"}</p>
        </div>
        <button
          type="button"
          onClick={() => setSelectedContract(null)}
        >
          Đóng
        </button>
      </div>

      <div className="contract-detail-grid">
        <div><strong>Sinh viên</strong><p>{selectedContract.studentName}</p></div>
        <div><strong>Mã sinh viên</strong><p>{selectedContract.studentCode}</p></div>
        <div><strong>Tòa nhà</strong><p>{selectedContract.building}</p></div>
        <div><strong>Phòng</strong><p>{selectedContract.roomNumber}</p></div>
        <div><strong>Ngày bắt đầu</strong><p>{selectedContract.startDate}</p></div>
        <div><strong>Ngày kết thúc</strong><p>{selectedContract.endDate}</p></div>
        <div><strong>Trạng thái</strong><p>{displayStatus(selectedContract.status)}</p></div>
        <div><strong>Ngày chấm dứt</strong><p>{selectedContract.terminatedOn || "Chưa chấm dứt"}</p></div>
        {selectedContract.terminationReason && (
          <div><strong>Lý do chấm dứt</strong><p>{selectedContract.terminationReason}</p></div>
        )}
      </div>
      <ContractActions
        contract={selectedContract}
        isStaff={!isStudent}
        onChanged={(contract) => {
          setSelectedContract(contract);
          void loadData();
        }}
      />
      <button
        type="button"
        className="ct-open"
        onClick={() => {
          setDocumentId(selectedContract.id);
          setSelectedContract(null);
        }}
      >
        Xem và in hợp đồng
      </button>
      <ContractFilePanel
        contractId={selectedContract.id}
        isAdmin={isAdmin}
        onChanged={() => setHistoryVersion((v) => v + 1)}
      />
      <ContractHistory
        key={`${selectedContract.id}-${historyVersion}`}
        contract={selectedContract}
      />
    </div>
  </div>,
  document.body
)}
            </section>
          )}

          {templateModalOpen && (
            <ContractTemplateModal onClose={() => setTemplateModalOpen(false)} />
          )}

          {page === "invoices" && <InvoicesPage />}

          {page === "readings" && <ReadingsPage />}

          {page === "applications" && <ApplicationsPage onChanged={() => void loadData()} />}

          {page === "my-applications" && <MyApplicationsPage />}

          {page === "my-contracts" && <MyContractsPage />}

          {documentId && (
            <ContractDocumentView contractId={documentId} onClose={() => setDocumentId(null)} />
          )}

          {page === "dashboard" && <DashboardPage />}

          {page === "my-invoices" && <MyInvoicesPage />}

          {page === "my-qr" && <MyQrPage />}

          {page === "gate" && (
            <div className="gate-stack">
              <GateScannerPanel onScanned={() => setGateLogVersion((v) => v + 1)} />
              <GateLogsPage key={gateLogVersion} />
            </div>
          )}

          <footer className="page-footer">
            © 2026 DormHub · Dormitory Management System
          </footer>
        </div>
      </main>
    </div>
  );
}

function StatCard({
  title,
  value,
  note,
  icon,
}: {
  title: string;
  value: number;
  note: string;
  icon: React.ReactNode;
}) {
  return (
    <section className="stat-card">
      <div className="stat-top">
        <span>{title}</span>
        <div className="stat-icon">{icon}</div>
      </div>
      <strong>{value.toLocaleString("vi-VN")}</strong>
      <p>{note}</p>
    </section>
  );
}

function RoomTable({ rooms }: { rooms: Room[] }) {
  if (!rooms.length) return <EmptyTable />;

  return (
    <div className="table-scroll">
      <table>
        <thead>
          <tr>
            <th>Tòa nhà</th>
            <th>Phòng</th>
            <th>Sức chứa</th>
            <th>Đang ở</th>
            <th>Giá mỗi tháng</th>
            <th>Trạng thái</th>
          </tr>
        </thead>
        <tbody>
          {rooms.map((room) => (
            <tr key={room.id}>
              <td>{room.building}</td>
              <td><strong>{room.number}</strong></td>
              <td>{room.capacity}</td>
              <td>{room.occupied}</td>
              <td>{money(room.monthlyPrice)}</td>
              <td><span className="status-pill">{displayRoomStatus(room.status)}</span></td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

function ContractTable({
  contracts,
  onView
}: {
  contracts: Contract[];
  onView: (id: string) => void;
}) {
  if (!contracts.length) return <EmptyTable />;

  return (
    <div className="table-scroll">
      <table>
        <thead>
          <tr>
            <th>Sinh viên</th>
            <th>Mã sinh viên</th>
            <th>Tòa nhà</th>
            <th>Phòng</th>
            <th>Ngày bắt đầu</th>
            <th>Ngày kết thúc</th>
            <th>Trạng thái</th>
            <th>Thao tác</th>
          </tr>
        </thead>
        <tbody>
          {contracts.map((contract) => (
            <tr key={contract.id}>
              <td>{contract.studentName}</td>
              <td>{contract.studentCode}</td>
              <td>{contract.building}</td>
              <td>{contract.roomNumber}</td>
              <td>{contract.startDate}</td>
              <td>{contract.endDate}</td>
              <td><span className="status-pill">{displayStatus(contract.status)}</span></td>
              <td>
  <button
    type="button"
    onClick={() => onView(contract.id)}
  >
    Xem chi tiết
  </button>
</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

function InvoiceTable({ invoices }: { invoices: Invoice[] }) {
  if (!invoices.length) return <EmptyTable />;

  return (
    <div className="table-scroll">
      <table>
        <thead>
          <tr>
            <th>Sinh viên</th>
            <th>Phòng</th>
            <th>Kỳ hóa đơn</th>
            <th>Tiền phòng</th>
            <th>Tổng tiền</th>
            <th>Trạng thái</th>
          </tr>
        </thead>
        <tbody>
          {invoices.map((invoice) => (
            <tr key={invoice.id}>
              <td>{invoice.studentName}</td>
              <td>{invoice.roomNumber}</td>
              <td>{invoice.month}/{invoice.year}</td>
              <td>{money(invoice.roomFee)}</td>
              <td><strong>{money(invoice.totalAmount)}</strong></td>
              <td><span className={invoiceStatusClass(invoice)}>{invoiceStatusLabel(invoice)}</span></td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

function EmptyTable() {
  return (
    <div className="empty-table">
      Chưa có dữ liệu để hiển thị.
    </div>
  );
}

export default App;
