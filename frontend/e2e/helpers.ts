import { expect, type APIRequestContext, type Page } from "@playwright/test";

export const API_URL = process.env.E2E_API_URL ?? "http://localhost:8080/api";
export const STUDENT_PASSWORD = "Student@123";

export async function apiLogin(
  api: APIRequestContext,
  username: string,
  password: string
): Promise<string> {
  const response = await api.post(`${API_URL}/auth/login`, { data: { username, password } });
  expect(response.ok(), `API login as ${username}`).toBeTruthy();
  return (await response.json()).accessToken as string;
}

export async function loginViaUi(page: Page, username: string, password: string) {
  await page.goto("/");
  await page.getByLabel("Tên đăng nhập").fill(username);
  await page.getByLabel("Mật khẩu").fill(password);
  await page.getByRole("button", { name: "Đăng nhập" }).click();
}

const isoDate = (date: Date) =>
  date.toLocaleDateString("sv-SE", { timeZone: "Asia/Ho_Chi_Minh" });

export interface DormFixture {
  studentCode: string;
  studentName: string;
  roomNumber: string;
}

/**
 * Tạo dữ liệu riêng cho mỗi lần chạy bằng API (phòng mới, sinh viên mới, hợp đồng, hóa đơn)
 * để các test không phụ thuộc dữ liệu mẫu và không làm hỏng nhau khi chạy lại.
 */
export async function createDormFixture(
  api: APIRequestContext,
  options: { withInvoice?: boolean; withContract?: boolean } = {}
): Promise<DormFixture> {
  const token = await apiLogin(api, "admin", "Admin@123");
  const headers = { Authorization: `Bearer ${token}` };
  const suffix = `${Date.now()}`.slice(-8);

  const buildings = await (await api.get(`${API_URL}/buildings`, { headers })).json();
  const room = await (
    await api.post(`${API_URL}/rooms`, {
      headers,
      data: { buildingId: buildings[0].id, number: `E${suffix}`, capacity: 2, monthlyPrice: 300000 },
    })
  ).json();

  const studentCode = `E2E${suffix}`;
  const studentName = `E2E Student ${suffix}`;
  const studentResponse = await api.post(`${API_URL}/students`, {
    headers,
    data: { studentCode, fullName: studentName, email: null, phone: null, password: STUDENT_PASSWORD },
  });
  expect(studentResponse.ok(), "create student").toBeTruthy();
  const student = await studentResponse.json();

  if (options.withContract === false) return { studentCode, studentName, roomNumber: `E${suffix}` };

  const today = new Date();
  const end = new Date(today);
  end.setMonth(end.getMonth() + 3);
  const contractResponse = await api.post(`${API_URL}/contracts`, {
    headers,
    data: { studentId: student.id, roomId: room.id, startDate: isoDate(today), endDate: isoDate(end) },
  });
  expect(contractResponse.ok(), "create contract").toBeTruthy();
  const contract = await contractResponse.json();

  // Hoàn tất quy trình xác nhận 2 bước để hợp đồng có hiệu lực (Active)
  const staffConfirmResponse = await api.post(`${API_URL}/contracts/${contract.id}/staff-confirm`, { headers });
  expect(staffConfirmResponse.ok(), "staff confirm contract").toBeTruthy();
  const studentToken = await apiLogin(api, studentCode, STUDENT_PASSWORD);
  const studentConfirmResponse = await api.post(`${API_URL}/contracts/${contract.id}/student-confirm`, {
    headers: { Authorization: `Bearer ${studentToken}` },
  });
  expect(studentConfirmResponse.ok(), "student confirm contract").toBeTruthy();

  if (options.withInvoice) {
    // 100 kWh = 225.000 ₫, 10 m³ = 100.000 ₫, tiền phòng 300.000 ₫ -> 625.000 ₫ cho một sinh viên
    const invoiceResponse = await api.post(`${API_URL}/invoices/generate`, {
      headers,
      data: {
        roomId: room.id,
        month: today.getMonth() + 1,
        year: today.getFullYear(),
        electricReading: 100,
        waterReading: 10,
      },
    });
    expect(invoiceResponse.ok(), "generate invoices").toBeTruthy();
  }

  return { studentCode, studentName, roomNumber: `E${suffix}` };
}
