import axios from "axios";

// Địa chỉ API: đặt VITE_API_URL khi triển khai (ví dụ trên Vercel), mặc định là API chạy local.
const api = axios.create({
  baseURL: import.meta.env.VITE_API_URL ?? "http://localhost:8080/api",
  headers: {
    "Content-Type": "application/json",
  },
});

// Automatically attach JWT token to API requests.
api.interceptors.request.use((config) => {
  const token = localStorage.getItem("dormhub_token");

  if (token) {
    config.headers.Authorization = `Bearer ${token}`;
  }

  return config;
});

// ==================== AUTHENTICATION ====================

export interface LoginRequest {
  username: string;
  password: string;
}

export interface LoginResponse {
  accessToken: string;
  expiresAtUtc: string;
  role: string;
  studentId: string | null;
}

export const login = async (
  username: string,
  password: string
): Promise<LoginResponse> => {
  const response = await api.post<LoginResponse>("/auth/login", {
    username,
    password,
  });

  localStorage.setItem("dormhub_token", response.data.accessToken);
  localStorage.setItem("dormhub_role", response.data.role);

  return response.data;
};

export const getCurrentUser = async () => {
  const response = await api.get("/auth/me");
  return response.data;
};

export const logout = () => {
  localStorage.removeItem("dormhub_token");
  localStorage.removeItem("dormhub_role");
};

// ==================== BUILDINGS ====================

export interface Building {
  id: string;
  name: string;
  address: string | null;
}

export interface CreateBuildingRequest {
  name: string;
  address?: string | null;
}

export interface UpdateBuildingRequest {
  name: string;
  address?: string | null;
}

export const getBuildings = async (): Promise<Building[]> => {
  const response = await api.get<Building[]>("/buildings");
  return response.data;
};

export const createBuilding = async (
  data: CreateBuildingRequest
): Promise<Building> => {
  const response = await api.post<Building>("/buildings", data);
  return response.data;
};

export const updateBuilding = async (
  id: string,
  data: UpdateBuildingRequest
): Promise<Building> => {
  const response = await api.put<Building>(`/buildings/${id}`, data);
  return response.data;
};

// ==================== ROOMS ====================

export interface Room {
  id: string;
  building: string;
  number: string;
  capacity: number;
  occupied: number;
  monthlyPrice: number;
  status: string;
}

export interface CreateRoomRequest {
  buildingId: string;
  number: string;
  capacity: number;
  monthlyPrice: number;
}

export interface UpdateRoomRequest {
  capacity?: number | null;
  status?: string | null;
  monthlyPrice?: number | null;
}

export interface RoomResident {
  contractId: string;
  studentId: string;
  studentCode: string;
  fullName: string;
  startDate: string;
  endDate: string;
}

export interface TransferRoomRequest {
  contractId: string;
  targetRoomId: string;
}

export const getRooms = async (params?: {
  onlyWithVacancy?: boolean;
  buildingId?: string;
}): Promise<Room[]> => {
  const response = await api.get<Room[]>("/rooms", { params });
  return response.data;
};

export const getRoom = async (id: string): Promise<Room> => {
  const response = await api.get<Room>(`/rooms/${id}`);
  return response.data;
};

export const createRoom = async (
  data: CreateRoomRequest
): Promise<Room> => {
  const response = await api.post<Room>("/rooms", data);
  return response.data;
};

export const updateRoom = async (
  id: string,
  data: UpdateRoomRequest
): Promise<Room> => {
  const response = await api.patch<Room>(`/rooms/${id}`, data);
  return response.data;
};

export const getRoomResidents = async (roomId: string): Promise<RoomResident[]> => {
  const response = await api.get<RoomResident[]>(`/rooms/${roomId}/residents`);
  return response.data;
};

export const transferRoom = async (
  data: TransferRoomRequest
): Promise<Contract> => {
  const response = await api.post<Contract>("/rooms/transfer", data);
  return response.data;
};

// ==================== STUDENTS ====================

export interface Student {
  id: string;
  studentCode: string;
  fullName: string;
  email: string | null;
  phone: string | null;
}

export interface CreateStudentRequest {
  studentCode: string;
  fullName: string;
  email?: string | null;
  phone?: string | null;
  password: string;
}

export interface UpdateStudentRequest {
  fullName: string;
  email?: string | null;
  phone?: string | null;
}

export const getStudents = async (
  search?: string
): Promise<Student[]> => {
  const response = await api.get<Student[]>("/students", {
    params: search ? { search } : {},
  });
  return response.data;
};

export const createStudent = async (
  data: CreateStudentRequest
): Promise<Student> => {
  const response = await api.post<Student>("/students", data);
  return response.data;
};

export const updateStudent = async (
  id: string,
  data: UpdateStudentRequest
): Promise<Student> => {
  const response = await api.put<Student>(`/students/${id}`, data);
  return response.data;
};

// ==================== CONTRACTS ====================

export interface Contract {
  id: string;
  studentId: string;
  studentCode: string;
  studentName: string;
  roomId: string;
  building: string;
  roomNumber: string;
  startDate: string;
  endDate: string;
  status: string;
  terminatedOn: string | null;
}

export interface CreateContractRequest {
  studentId: string;
  roomId: string;
  startDate: string;
  endDate: string;
}

export interface RenewContractRequest {
  newEndDate: string;
}

export const getContracts = async (): Promise<Contract[]> => {
  const response = await api.get<Contract[]>("/contracts");
  return response.data;
};
export const getContract = async (id: string): Promise<Contract> => {
  const response = await api.get<Contract>(`/contracts/${id}`);
  return response.data;
};

export const createContract = async (
  data: CreateContractRequest
): Promise<Contract> => {
  const response = await api.post<Contract>("/contracts", data);
  return response.data;
};

export const terminateContract = async (
  id: string
): Promise<Contract> => {
  const response = await api.post<Contract>(
    `/contracts/${id}/terminate`
  );
  return response.data;
};

export const renewContract = async (
  id: string,
  data: RenewContractRequest
): Promise<Contract> => {
  const response = await api.post<Contract>(
    `/contracts/${id}/renew`,
    data
  );
  return response.data;
};

// ==================== INVOICES ====================

export interface Invoice {
  id: string;
  contractId: string;
  studentCode: string;
  studentName: string;
  building: string;
  roomNumber: string;
  month: number;
  year: number;
  electricKwh: number;
  waterM3: number;
  electricAmount: number;
  waterAmount: number;
  roomFee: number;
  totalAmount: number;
  status: string;
  dueDate: string;
  paidAtUtc: string | null;
}

/** Bỏ trống hai chỉ số khi tháng đó đã được ghi chỉ số trước đó (POST /readings). */
export interface GenerateInvoicesRequest {
  roomId: string;
  month: number;
  year: number;
  electricReading?: number | null;
  waterReading?: number | null;
}

export interface InvoiceFilters {
  month?: number;
  year?: number;
  status?: string;
}

export const getInvoices = async (
  filters?: InvoiceFilters
): Promise<Invoice[]> => {
  const response = await api.get<Invoice[]>("/invoices", {
    params: filters,
  });
  return response.data;
};

/** Hóa đơn của sinh viên đang đăng nhập. */
export const getMyInvoices = async (): Promise<Invoice[]> => {
  const response = await api.get<Invoice[]>("/me/invoices");
  return response.data;
};

export const generateInvoices = async (
  data: GenerateInvoicesRequest
): Promise<Invoice[]> => {
  const response = await api.post<Invoice[]>("/invoices/generate", data);
  return response.data;
};

/** Thanh toán giả lập: thu ngân đánh dấu hóa đơn đã thu tiền. */
export const payInvoice = async (id: string): Promise<Invoice> => {
  const response = await api.post<Invoice>(`/invoices/${id}/pay`);
  return response.data;
};

export interface BillShare {
  studentCode: string;
  studentName: string;
  electricKwh: number;
  waterM3: number;
  electricAmount: number;
  waterAmount: number;
  roomFee: number;
  totalAmount: number;
}

export interface BillPreview {
  roomId: string;
  building: string;
  roomNumber: string;
  month: number;
  year: number;
  previousElectric: number;
  previousWater: number;
  electricReading: number;
  waterReading: number;
  electricKwh: number;
  waterM3: number;
  electricTotal: number;
  waterTotal: number;
  residentCount: number;
  alreadyInvoiced: boolean;
  shares: BillShare[];
}

/** Tính thử tiền điện nước của một phòng, không lưu gì. */
export const previewInvoices = async (
  data: GenerateInvoicesRequest
): Promise<BillPreview> => {
  const response = await api.post<BillPreview>("/invoices/preview", data);
  return response.data;
};

// ==================== UTILITY READINGS ====================

export interface UtilityReading {
  id: string;
  roomId: string;
  building: string;
  roomNumber: string;
  month: number;
  year: number;
  previousElectric: number;
  previousWater: number;
  electricReading: number;
  waterReading: number;
  electricUsage: number;
  waterUsage: number;
  recordedAtUtc: string;
}

export interface RecordReadingRequest {
  roomId: string;
  month: number;
  year: number;
  electricReading: number;
  waterReading: number;
}

export const getReadings = async (params?: {
  roomId?: string;
  year?: number;
}): Promise<UtilityReading[]> => {
  const response = await api.get<UtilityReading[]>("/readings", { params });
  return response.data;
};

export const recordReading = async (
  data: RecordReadingRequest
): Promise<UtilityReading> => {
  const response = await api.post<UtilityReading>("/readings", data);
  return response.data;
};

// ==================== DASHBOARD ====================

export interface MonthlyRevenue {
  month: number;
  billed: number;
  collected: number;
}

export interface Dashboard {
  year: number;
  totalRooms: number;
  vacantRooms: number;
  totalBeds: number;
  occupiedBeds: number;
  studentCount: number;
  activeContracts: number;
  totalRevenue: number;
  yearRevenue: number;
  unpaidInvoices: number;
  unpaidAmount: number;
  overdueInvoices: number;
  monthly: MonthlyRevenue[];
}

export const getDashboard = async (year?: number): Promise<Dashboard> => {
  const response = await api.get<Dashboard>("/dashboard", {
    params: year ? { year } : {},
  });
  return response.data;
};

// ==================== ERRORS ====================

/** Lấy thông báo lỗi nghiệp vụ (ProblemDetails.detail) từ phản hồi của API. */
export const getErrorMessage = (error: unknown, fallback: string): string => {
  if (axios.isAxiosError(error)) {
    const detail = (error.response?.data as { detail?: unknown } | undefined)
      ?.detail;
    if (typeof detail === "string" && detail) return detail;
  }
  return fallback;
};

// ==================== GATE ====================

export interface GateLog {
  id?: string;
  contractId?: string | null;
  granted?: boolean;
  reason?: string;
  studentCode?: string | null;
  studentName?: string | null;
  room?: string | null;
  scannedAtUtc?: string;
}

export interface GateLogFilters {
  granted?: boolean;
  /** yyyy-MM-dd, giờ Việt Nam */
  from?: string;
  to?: string;
  studentCode?: string;
}

export interface GateScanRequest {
  token: string;
}

export interface GateScanResult {
  granted: boolean;
  reason: string;
  studentCode: string | null;
  studentName: string | null;
  room: string | null;
}

export interface GateAccessCode {
  contractId: string;
  studentCode: string;
  studentName: string;
  building: string;
  roomNumber: string;
  startDate: string;
  endDate: string;
  token: string;
  expiresAtUtc: string;
  isRevoked: boolean;
}

export const getGateLogs = async (
  take = 50,
  filters: GateLogFilters = {}
): Promise<GateLog[]> => {
  const response = await api.get<GateLog[]>("/gate/logs", {
    params: { take, ...filters },
  });
  return response.data;
};

export const scanGate = async (
  data: GateScanRequest
): Promise<GateScanResult> => {
  const response = await api.post<GateScanResult>("/gate/scan", data);
  return response.data;
};

export const getMyQr = async (): Promise<GateAccessCode> => {
  const response = await api.get<GateAccessCode>("/me/qr");
  return response.data;
};

export const getGateQr = async (
  contractId: string
): Promise<GateAccessCode> => {
  const response = await api.get<GateAccessCode>(`/gate/qr/${contractId}`);
  return response.data;
};

export const getContractQrBlob = async (contractId: string): Promise<Blob> => {
  const response = await api.get<Blob>(`/contracts/${contractId}/qr`, {
    responseType: "blob",
  });
  return response.data;
};

export default api;