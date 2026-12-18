import type { MonthlyRevenue } from "../../services/api";
import { money } from "./format";
import "./billing.css";

interface Props {
  data: MonthlyRevenue[];
}

const WIDTH = 720;
const HEIGHT = 260;
const PAD = { top: 16, right: 12, bottom: 30, left: 12 };

/** Biểu đồ cột (SVG thuần): doanh thu đã lập hóa đơn và đã thu theo từng tháng. */
export default function RevenueChart({ data }: Props) {
  const max = Math.max(1, ...data.map((item) => Math.max(item.billed, item.collected)));
  const innerWidth = WIDTH - PAD.left - PAD.right;
  const innerHeight = HEIGHT - PAD.top - PAD.bottom;
  const slot = innerWidth / Math.max(1, data.length);
  const barWidth = Math.min(22, slot / 2.4);
  const y = (value: number) => PAD.top + innerHeight - (value / max) * innerHeight;

  return (
    <figure className="bl-chart">
      <svg
        viewBox={`0 0 ${WIDTH} ${HEIGHT}`}
        role="img"
        aria-label="Biểu đồ doanh thu theo tháng"
      >
        <line x1={PAD.left} x2={WIDTH - PAD.right} y1={y(0)} y2={y(0)} className="bl-chart-axis" />
        {data.map((item, index) => {
          const center = PAD.left + slot * index + slot / 2;
          return (
            <g key={item.month}>
              <title>
                {`Tháng ${item.month}: lập ${money(item.billed)}, đã thu ${money(item.collected)}`}
              </title>
              <rect
                className="bl-bar-billed"
                x={center - barWidth - 1}
                y={y(item.billed)}
                width={barWidth}
                height={y(0) - y(item.billed)}
                rx="3"
              />
              <rect
                className="bl-bar-collected"
                x={center + 1}
                y={y(item.collected)}
                width={barWidth}
                height={y(0) - y(item.collected)}
                rx="3"
              />
              <text x={center} y={HEIGHT - 10} textAnchor="middle" className="bl-chart-label">
                T{item.month}
              </text>
            </g>
          );
        })}
      </svg>
      <figcaption className="bl-legend">
        <span><i className="bl-dot bl-dot-billed" /> Đã lập hóa đơn</span>
        <span><i className="bl-dot bl-dot-collected" /> Đã thu</span>
      </figcaption>
    </figure>
  );
}
