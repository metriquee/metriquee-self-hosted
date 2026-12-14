import { useParams } from "react-router-dom";
import { useApp, usePalette } from "../lib/appContext";
import { useMetrics } from "../lib/hooks";
import { rangePreset } from "../lib/time";
import { bytesToMb, fmtNum } from "../lib/format";
import { lastValue, multiSeries, pointsToXY } from "../lib/series";
import { Chart } from "../components/Chart";
import { Card, ProblemBanner, Skeleton } from "../components/ui";

export function MetricsPage() {
  const { appId = "" } = useParams();
  const { theme, range } = useApp();
  const pal = usePalette();
  const { data, isLoading, error, refetch } = useMetrics(appId, ["cpu", "memory", "gc", "threadpool", "rps"]);

  if (error)
    return (
      <div style={{ padding: 22 }}>
        <ProblemBanner error={error} onRetry={() => refetch()} />
      </div>
    );

  const s = data?.series;
  const cpuLast = lastValue(s?.cpu);
  const memLast = lastValue(s?.memory);
  const rpsLast = lastValue(s?.rps);
  const gen2Last = lastValue(s?.gcGen2);

  const kpis = [
    { label: "CPU process", value: cpuLast == null ? "—" : cpuLast.toFixed(1), unit: "%" },
    { label: "Working set", value: memLast == null ? "—" : fmtNum(bytesToMb(memLast)), unit: "MB" },
    { label: "Requests / sec", value: rpsLast == null ? "—" : rpsLast.toFixed(1), unit: "rps" },
    { label: "GC gen 2", value: gen2Last == null ? "—" : gen2Last.toFixed(gen2Last < 10 ? 1 : 0), unit: "per min" },
  ];

  return (
    <div style={{ padding: "18px 22px 40px" }}>
      <div style={{ marginBottom: 14 }}>
        <h1 style={{ margin: 0, fontSize: "var(--fs-subtitle)", fontWeight: "var(--fw-bold)" }}>Runtime metrics</h1>
        <p style={{ margin: "4px 0 0", fontSize: "var(--fs-caption)", color: "var(--text-2)" }}>
          .NET process &amp; GC counters · {rangePreset(range).longLabel} · step {data?.step ?? "—"}
        </p>
      </div>

      <div style={{ display: "grid", gridTemplateColumns: "repeat(4,1fr)", gap: 12, marginBottom: 14 }}>
        {kpis.map((k) => (
          <div key={k.label} className="card" style={{ padding: "13px 15px" }}>
            <div
              style={{
                fontSize: "var(--fs-caption)",
                fontWeight: "var(--fw-bold)",
                letterSpacing: ".04em",
                textTransform: "uppercase",
                color: "var(--text-3)",
              }}
            >
              {k.label}
            </div>
            <div style={{ display: "flex", alignItems: "baseline", gap: 5, marginTop: 7 }}>
              <span className="mono" style={{ fontSize: "var(--fs-h3)", fontWeight: "var(--fw-bold)" }}>
                {k.value}
              </span>
              <span style={{ fontSize: "var(--fs-caption)", color: "var(--text-3)" }}>{k.unit}</span>
            </div>
          </div>
        ))}
      </div>

      <div style={{ display: "grid", gridTemplateColumns: "1fr 1fr", gap: 12 }}>
        <ChartCard title="CPU usage" legend="· %">
          {isLoading ? (
            <Skeleton height={170} />
          ) : (
            <Chart kind="area" height={170} line={pal.accent} theme={theme} unit="%" data={pointsToXY(s?.cpu)} />
          )}
        </ChartCard>

        <ChartCard title="Memory" legend={<span style={{ color: "var(--info)" }}>● Working set MB</span>}>
          {isLoading ? (
            <Skeleton height={170} />
          ) : (
            <Chart
              kind="area"
              height={170}
              line={pal.info}
              theme={theme}
              unit="MB"
              data={pointsToXY(s?.memory, bytesToMb)}
            />
          )}
        </ChartCard>

        <ChartCard
          title="GC collections per minute"
          legend={
            <>
              <span style={{ color: "var(--info)" }}>● Gen 0</span>
              <span style={{ color: "var(--warn)" }}>● Gen 1</span>
              <span style={{ color: "var(--err)" }}>● Gen 2</span>
            </>
          }
        >
          {isLoading ? (
            <Skeleton height={170} />
          ) : (
            <Chart
              kind="multiline"
              height={170}
              theme={theme}
              data={multiSeries(s?.gcGen0, [
                { points: s?.gcGen0, name: "Gen 0", color: pal.info },
                { points: s?.gcGen1, name: "Gen 1", color: pal.warn },
                { points: s?.gcGen2, name: "Gen 2", color: pal.err },
              ])}
            />
          )}
        </ChartCard>

        <ChartCard
          title="ThreadPool (available)"
          legend={
            <>
              <span style={{ color: "var(--accent-2)" }}>● Worker</span>
              <span style={{ color: "var(--info)" }}>● Completion port</span>
            </>
          }
        >
          {isLoading ? (
            <Skeleton height={170} />
          ) : (
            <Chart
              kind="multiline"
              height={170}
              theme={theme}
              data={multiSeries(s?.threadpoolAvailableWorker, [
                { points: s?.threadpoolAvailableWorker, name: "Worker", color: pal.accent2 },
                { points: s?.threadpoolAvailableIo, name: "IO", color: pal.info },
              ])}
            />
          )}
        </ChartCard>
      </div>
    </div>
  );
}

function ChartCard({
  title,
  legend,
  children,
}: {
  title: string;
  legend?: React.ReactNode;
  children: React.ReactNode;
}) {
  return (
    <Card style={{ padding: "14px 16px 8px" }}>
      <div style={{ display: "flex", justifyContent: "space-between", marginBottom: 6 }}>
        <span style={{ fontSize: "var(--fs-caption)", fontWeight: "var(--fw-bold)" }}>{title}</span>
        <div
          className="mono"
          style={{ display: "flex", gap: 12, fontSize: "var(--fs-caption)", color: "var(--text-3)" }}
        >
          {legend}
        </div>
      </div>
      {children}
    </Card>
  );
}
