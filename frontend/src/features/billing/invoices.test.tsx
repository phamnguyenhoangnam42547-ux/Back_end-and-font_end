import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { getInvoices, payInvoice, type Invoice } from "../../services/api";
import InvoicesPage from "./InvoicesPage";
import { money } from "./format";

// Testing Library gộp khoảng trắng không ngắt trong DOM, nên chuẩn hóa chuỗi tiền tệ mong đợi tương tự.
const vnd = (value: number) => money(value).replace(/\s/g, " ");

// Chỉ giả lập các hàm gọi mạng; getErrorMessage và các kiểu vẫn dùng bản thật.
vi.mock("../../services/api", async (importOriginal) => {
  const actual = await importOriginal<typeof import("../../services/api")>();
  return { ...actual, getInvoices: vi.fn(), payInvoice: vi.fn() };
});

const makeInvoice = (overrides: Partial<Invoice> = {}): Invoice => ({
  id: "inv-1",
  contractId: "contract-1",
  studentCode: "SV001",
  studentName: "Nguyen Van An",
  building: "Block A",
  roomNumber: "A101",
  month: 11,
  year: 2026,
  electricKwh: 60,
  waterM3: 2,
  electricAmount: 125_000,
  waterAmount: 20_000,
  roomFee: 300_000,
  totalAmount: 445_000,
  status: "Unpaid",
  dueDate: "2099-12-31",
  paidAtUtc: null,
  ...overrides,
});

const unpaid = makeInvoice();
const paid = makeInvoice({
  id: "inv-2",
  studentCode: "SV002",
  studentName: "Tran Thi Binh",
  totalAmount: 462_500,
  status: "Paid",
  paidAtUtc: "2026-11-14T03:00:00Z",
});

const openDetailOfFirstInvoice = async () => {
  const user = userEvent.setup();
  render(<InvoicesPage />);
  await user.click(
    await screen.findByRole("button", { name: "Chi tiết hóa đơn Nguyen Van An 11/2026" })
  );
  return { user, dialog: await screen.findByRole("dialog") };
};

describe("Invoices and payment UI", () => {
  beforeEach(() => {
    vi.resetAllMocks();
    vi.mocked(getInvoices).mockResolvedValue([unpaid, paid]);
  });

  it("lists invoices with student, room, period, amount and status", async () => {
    render(<InvoicesPage />);

    const row = (await screen.findByText("Nguyen Van An")).closest("tr")!;
    expect(within(row).getByText("Block A - A101")).toBeInTheDocument();
    expect(within(row).getByText("11/2026")).toBeInTheDocument();
    expect(within(row).getByText(vnd(445_000))).toBeInTheDocument();
    expect(within(row).getByText("Chưa thanh toán")).toBeInTheDocument();

    const paidRow = screen.getByText("Tran Thi Binh").closest("tr")!;
    expect(within(paidRow).getByText("Đã thanh toán")).toBeInTheDocument();
  });

  it("filters by status through the API", async () => {
    vi.mocked(getInvoices).mockImplementation(async (filters) =>
      filters?.status === "Unpaid" ? [unpaid] : [unpaid, paid]
    );
    const user = userEvent.setup();
    render(<InvoicesPage />);
    await screen.findByText("Tran Thi Binh");

    await user.selectOptions(screen.getByLabelText("Trạng thái"), "Unpaid");

    await waitFor(() => expect(getInvoices).toHaveBeenLastCalledWith({ status: "Unpaid" }));
    await waitFor(() => expect(screen.queryByText("Tran Thi Binh")).not.toBeInTheDocument());
    expect(screen.getByText("Nguyen Van An")).toBeInTheDocument();
  });

  it("shows the electricity, water and room fee breakdown in the detail dialog", async () => {
    const { dialog } = await openDetailOfFirstInvoice();

    expect(within(dialog).getByText("Hóa đơn tháng 11/2026")).toBeInTheDocument();
    expect(within(dialog).getByText("(60 kWh)")).toBeInTheDocument();
    expect(within(dialog).getByText("(2 m³)")).toBeInTheDocument();
    expect(within(dialog).getByText(vnd(125_000))).toBeInTheDocument();
    expect(within(dialog).getByText(vnd(20_000))).toBeInTheDocument();
    expect(within(dialog).getByText(vnd(300_000))).toBeInTheDocument();
    expect(within(dialog).getByText(vnd(445_000))).toBeInTheDocument();
  });

  it("collects the payment after confirmation and marks the invoice as paid", async () => {
    vi.mocked(payInvoice).mockResolvedValue({
      ...unpaid,
      status: "Paid",
      paidAtUtc: "2026-11-14T03:00:00Z",
    });
    const { user, dialog } = await openDetailOfFirstInvoice();

    await user.click(within(dialog).getByRole("button", { name: "Thu tiền" }));
    expect(within(dialog).getByText(/Xác nhận đã thu/)).toBeInTheDocument();
    expect(payInvoice).not.toHaveBeenCalled(); // nothing is charged before the confirmation

    await user.click(within(dialog).getByRole("button", { name: "Xác nhận thanh toán" }));

    await waitFor(() => expect(payInvoice).toHaveBeenCalledWith("inv-1"));
    expect(await within(dialog).findByText("Đã thanh toán")).toBeInTheDocument();
    expect(within(dialog).queryByRole("button", { name: "Thu tiền" })).not.toBeInTheDocument();

    await user.click(within(dialog).getByRole("button", { name: "Đóng" }));
    const row = screen.getByText("Nguyen Van An").closest("tr")!;
    expect(within(row).getByText("Đã thanh toán")).toBeInTheDocument();
  });

  it("shows the server's message when the payment fails and keeps the invoice unpaid", async () => {
    vi.mocked(payInvoice).mockRejectedValue(
      Object.assign(new Error("Request failed"), {
        isAxiosError: true,
        response: { status: 409, data: { detail: "Invoice is already paid." } },
      })
    );
    const { user, dialog } = await openDetailOfFirstInvoice();

    await user.click(within(dialog).getByRole("button", { name: "Thu tiền" }));
    await user.click(within(dialog).getByRole("button", { name: "Xác nhận thanh toán" }));

    expect(await within(dialog).findByRole("alert")).toHaveTextContent("Invoice is already paid.");
    expect(within(dialog).getByRole("button", { name: "Xác nhận thanh toán" })).toBeEnabled();
    expect(within(dialog).queryByText("Đã thanh toán")).not.toBeInTheDocument();
  });
});
