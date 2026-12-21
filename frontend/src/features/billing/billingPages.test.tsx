import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import {
  generateInvoices,
  getDashboard,
  getGateLogs,
  getMyInvoices,
  getReadings,
  getRooms,
  previewInvoices,
  type BillPreview,
  type Dashboard,
  type Invoice,
  type Room,
} from "../../services/api";
import DashboardPage from "./DashboardPage";
import GateLogsPage from "./GateLogsPage";
import MyInvoicesPage from "./MyInvoicesPage";
import ReadingsPage from "./ReadingsPage";
import { money } from "./format";

const vnd = (value: number) => money(value).replace(/\s/g, " ");

vi.mock("../../services/api", async (importOriginal) => {
  const actual = await importOriginal<typeof import("../../services/api")>();
  return {
    ...actual,
    getRooms: vi.fn(),
    getReadings: vi.fn(),
    previewInvoices: vi.fn(),
    generateInvoices: vi.fn(),
    getMyInvoices: vi.fn(),
    getDashboard: vi.fn(),
    getGateLogs: vi.fn(),
  };
});

const room: Room = {
  id: "room-1",
  building: "Block A",
  number: "A101",
  capacity: 4,
  occupied: 2,
  monthlyPrice: 300_000,
  status: "Available",
};

const samplePreview: BillPreview = {
  roomId: "room-1",
  building: "Block A",
  roomNumber: "A101",
  month: 11,
  year: 2026,
  previousElectric: 0,
  previousWater: 0,
  electricReading: 120,
  waterReading: 4,
  electricKwh: 120,
  waterM3: 4,
  electricTotal: 285_000,
  waterTotal: 40_000,
  residentCount: 2,
  alreadyInvoiced: false,
  shares: [
    {
      studentCode: "SV001",
      studentName: "Nguyen Van An",
      electricKwh: 60,
      waterM3: 2,
      electricAmount: 142_500,
      waterAmount: 20_000,
      roomFee: 300_000,
      totalAmount: 462_500,
    },
  ],
};

const sampleInvoice: Invoice = {
  id: "inv-my-1",
  contractId: "c-1",
  studentCode: "SV001",
  studentName: "Nguyen Van An",
  building: "Block A",
  roomNumber: "A101",
  month: 11,
  year: 2026,
  electricKwh: 60,
  waterM3: 2,
  electricAmount: 142_500,
  waterAmount: 20_000,
  roomFee: 300_000,
  totalAmount: 462_500,
  status: "Unpaid",
  dueDate: "2099-12-31",
  paidAtUtc: null,
};

const sampleDashboard: Dashboard = {
  year: 2026,
  totalRooms: 5,
  vacantRooms: 3,
  totalBeds: 20,
  occupiedBeds: 6,
  studentCount: 10,
  activeContracts: 6,
  totalRevenue: 1_500_000,
  yearRevenue: 900_000,
  unpaidInvoices: 2,
  unpaidAmount: 925_000,
  overdueInvoices: 1,
  monthly: Array.from({ length: 12 }, (_, idx) => ({
    month: idx + 1,
    billed: idx === 10 ? 1_000_000 : 0,
    collected: idx === 10 ? 500_000 : 0,
  })),
};

describe("Billing additional pages", () => {
  beforeEach(() => {
    vi.resetAllMocks();
  });

  it("ReadingsPage previews and generates invoices for a selected room", async () => {
    vi.mocked(getRooms).mockResolvedValue([room]);
    vi.mocked(getReadings).mockResolvedValue([]);
    vi.mocked(previewInvoices).mockResolvedValue(samplePreview);
    vi.mocked(generateInvoices).mockResolvedValue([sampleInvoice]);

    const user = userEvent.setup();
    render(<ReadingsPage />);

    await screen.findByRole("option", { name: /Block A - A101/ });
    await user.selectOptions(screen.getByLabelText("Phòng"), "room-1");
    await user.type(screen.getByLabelText("Chỉ số điện mới (kWh)"), "120");
    await user.type(screen.getByLabelText("Chỉ số nước mới (m³)"), "4");

    await user.click(screen.getByRole("button", { name: "Tính thử" }));
    const previewSection = await screen.findByRole("region", { name: "Kết quả tính thử" });
    expect(within(previewSection).getByText("Nguyen Van An")).toBeInTheDocument();
    expect(within(previewSection).getByText(vnd(462_500))).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: "Tạo hóa đơn" }));
    expect(await screen.findByRole("status")).toHaveTextContent("Đã tạo 1 hóa đơn");
  });

  it("MyInvoicesPage shows student's own invoices without a pay button", async () => {
    vi.mocked(getMyInvoices).mockResolvedValue([sampleInvoice]);

    const user = userEvent.setup();
    render(<MyInvoicesPage />);

    expect(await screen.findByText(/Bạn còn 1 hóa đơn chưa thanh toán/)).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Xem hóa đơn tháng 11/2026" }));

    const dialog = await screen.findByRole("dialog");
    expect(within(dialog).getByText(vnd(462_500))).toBeInTheDocument();
    expect(within(dialog).queryByRole("button", { name: "Thu tiền" })).not.toBeInTheDocument();
  });

  it("DashboardPage renders overview stats and monthly revenue chart", async () => {
    vi.mocked(getDashboard).mockResolvedValue(sampleDashboard);

    render(<DashboardPage />);

    expect(await screen.findByText("3/5")).toBeInTheDocument();
    expect(screen.getByText("6/20 giường đã có người")).toBeInTheDocument();
    expect(screen.getByText("2 hóa đơn, 1 quá hạn")).toBeInTheDocument();
    expect(screen.getByRole("img", { name: "Biểu đồ doanh thu theo tháng" })).toBeInTheDocument();
  });

  it("GateLogsPage displays scan history and filters by student code", async () => {
    vi.mocked(getGateLogs).mockResolvedValue([
      {
        id: "log-1",
        granted: true,
        reason: "Access granted.",
        studentCode: "SV001",
        studentName: "Nguyen Van An",
        room: "Block A-A101",
        scannedAtUtc: "2026-11-14T03:00:00Z",
      },
    ]);

    const user = userEvent.setup();
    render(<GateLogsPage />);

    expect(await screen.findByText("Nguyen Van An")).toBeInTheDocument();
    const table = screen.getByRole("table");
    expect(within(table).getByText("Cho vào")).toBeInTheDocument();

    await user.type(screen.getByLabelText("Mã sinh viên"), "sv001");
    await waitFor(() =>
      expect(getGateLogs).toHaveBeenLastCalledWith(100, { studentCode: "sv001" })
    );
  });
});
