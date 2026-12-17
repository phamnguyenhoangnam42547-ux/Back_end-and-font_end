import { defineConfig, devices } from "@playwright/test";

// Chạy: npm run e2e  (cần API chạy ở http://localhost:8080, ví dụ: docker compose up)
// Đổi địa chỉ bằng biến môi trường E2E_BASE_URL (giao diện) và E2E_API_URL (API).
const baseURL = process.env.E2E_BASE_URL ?? "http://localhost:5173";

export default defineConfig({
  testDir: "./e2e",
  timeout: 30_000,
  expect: { timeout: 7_000 },
  fullyParallel: false,
  workers: 1,
  reporter: [["list"], ["html", { open: "never" }]],
  use: {
    baseURL,
    trace: "retain-on-failure",
    screenshot: "only-on-failure",
  },
  projects: [{ name: "chromium", use: { ...devices["Desktop Chrome"] } }],
  // Tự bật giao diện (vite dev) nếu không trỏ tới một địa chỉ có sẵn.
  webServer: process.env.E2E_BASE_URL
    ? undefined
    : {
        command: "npm run dev -- --port 5173 --strictPort",
        url: baseURL,
        reuseExistingServer: true,
        timeout: 60_000,
      },
});
