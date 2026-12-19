import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import {
  getContractDocument,
  getMyContracts,
  type Contract,
  type ContractDocument,
} from "../../services/api";
import MyContractsPage from "./MyContractsPage";
import { durationLabel, longDate } from "./format";

vi.mock("../../services/api", async (importOriginal) => {
  const actual = await importOriginal<typeof import("../../services/api")>();
  return { ...actual, getMyContracts: vi.fn(), getContractDocument: vi.fn() };
});

const contract: Contract = {
  id: "c-1",
  contractNumber: "HD-2026-0003",
  studentId: "s-1",
  studentCode: "SV003",
  studentName: "Le Van Cuong",
  roomId: "r-1",
  building: "Block A",
  roomNumber: "A102",
  startDate: "2027-01-04",
  endDate: "2027-06-04",
  status: "Active",
  terminatedOn: null,
  terminationReason: null,
};

const paper: ContractDocument = {
  id: "c-1",
  contractNumber: "HD-2026-0003",
  signedOn: "2026-12-19",
  studentCode: "SV003",
  studentName: "Le Van Cuong",
  studentEmail: null,
  studentPhone: "0900000003",
  building: "Block A",
  buildingAddress: null,
  roomNumber: "A102",
  roomCapacity: 4,
  monthlyPrice: 300_000,
  startDate: "2027-01-04",
  endDate: "2027-06-04",
  durationMonths: 5,
  durationDays: 151,
  status: "Active",
  terminatedOn: null,
  terminationReason: null,
};

const openPaper = async () => {
  const user = userEvent.setup();
  render(<MyContractsPage />);
  await user.click(await screen.findByRole("button", { name: "Xem hợp đồng HD-2026-0003" }));
  return user;
};

describe("Printable contract", () => {
  beforeEach(() => {
    vi.resetAllMocks();
    vi.mocked(getMyContracts).mockResolvedValue([contract]);
    vi.mocked(getContractDocument).mockResolvedValue(paper);
  });

  it("shows number, term and price, and prints", async () => {
    const print = vi.spyOn(window, "print").mockImplementation(() => {});
    const user = await openPaper();

    expect(await screen.findByText("Số: HD-2026-0003")).toBeInTheDocument();
    expect(screen.getByText("5 tháng")).toBeInTheDocument();
    expect(within(screen.getByRole("dialog")).getByText("04/01/2027")).toBeInTheDocument();
    expect(screen.getByText(/300\.000.*\/ người \/ tháng/)).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: "In / Lưu PDF" }));
    expect(print).toHaveBeenCalledOnce();
  });

  it("marks a terminated contract with its reason", async () => {
    vi.mocked(getContractDocument).mockResolvedValue({
      ...paper,
      status: "Terminated",
      terminatedOn: "2027-03-01",
      terminationReason: "Moved out",
    });
    await openPaper();

    expect(await screen.findByText(/đã chấm dứt ngày 01\/03\/2027. Lý do: Moved out/)).toBeInTheDocument();
  });

  it("shows an error and disables printing when loading fails", async () => {
    vi.mocked(getContractDocument).mockRejectedValue(new Error("network"));
    await openPaper();

    expect(await screen.findByRole("alert")).toHaveTextContent("Không thể tải hợp đồng.");
    expect(screen.getByRole("button", { name: "In / Lưu PDF" })).toBeDisabled();
  });

  it("formats term and date", () => {
    expect(durationLabel(null, 160)).toBe("160 ngày");
    expect(durationLabel(12, 365)).toBe("1 năm (12 tháng)");
    expect(durationLabel(24, 730)).toBe("2 năm (24 tháng)");
    expect(longDate("2027-01-04")).toBe("ngày 04 tháng 01 năm 2027");
  });
});
