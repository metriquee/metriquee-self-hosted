import { useParams } from "react-router-dom";
import { useApp, usePalette } from "../lib/appContext";
import { useMetrics } from "../lib/hooks";
import { rangePreset } from "../lib/time";
import { bytesToMb, fmtNum } from "../lib/format";
import { hasValues, lastValue, line, lines } from "../lib/series";
import { LegendItem } from "../components/charts/LegendItem";
import { TimeChart } from "../components/charts/TimeChart";
import { Card, ProblemBanner, Skeleton } from "../components/ui";
import css from "./MetricsPage.module.css";

export function MetricsPage() {
  const { appId = "" } = useParams();
  const { range } = useApp();
  const pal = usePalette();
  const { data, isLoading, error, refetch } = useMetrics(appId, [
    "cpu",
    "memory",
    "gc",
    "threadpool",
    "eventloop",
    "rps",
  ]);

  if (error)
    return (
      <div className={css.box}>
        <ProblemBanner error={error} onRetry={() => refetch()} />
      </div>
    );

  const s = data?.series;
  const cpuLast = lastValue(s?.cpu);
  const memLast = lastValue(s?.memory);
  const rpsLast = lastValue(s?.rps);
  const gen2Last = lastValue(s?.gcGen2);
  const loopLast = lastValue(s?.eventLoopDelay);

  // Runtime-specific metrics are shown only for apps that send them: GC and ThreadPool come from .NET,
  // the event loop from Node.js.
  const hasGc = hasValues(s?.gcGen0);
  const hasThreadPool = hasValues(s?.threadpoolAvailableWorker);
  const hasEventLoop = hasValues(s?.eventLoopDelay);

  const kpis = [
    { label: "CPU process", value: cpuLast == null ? "—" : cpuLast.toFixed(1), unit: "%" },
    { label: "Working set", value: memLast == null ? "—" : fmtNum(bytesToMb(memLast)), unit: "MB" },
    { label: "Requests / sec", value: rpsLast == null ? "—" : rpsLast.toFixed(1), unit: "rps" },
    ...(hasGc
      ? [
          {
            label: "GC gen 2",
            value: gen2Last == null ? "—" : gen2Last.toFixed(gen2Last < 10 ? 1 : 0),
            unit: "per min",
          },
        ]
      : []),
    ...(hasEventLoop
      ? [{ label: "Event loop delay", value: loopLast == null ? "—" : loopLast.toFixed(1), unit: "ms" }]
      : []),
  ];

  return (
    <div className={css.box2}>
      <div className={css.box3}>
        <h1 className={css.runtimeMetrics}>Runtime metrics</h1>
        <p className={css.text}>
          Process and runtime counters · {rangePreset(range).longLabel} · step {data?.step ?? "—"}
        </p>
      </div>

      <div className={css.grid}>
        {kpis.map((k) => (
          <div key={k.label} className={`card ${css.box4}`}>
            <div className={css.label}>{k.label}</div>
            <div className={css.row}>
              <span className={`mono ${css.value}`}>{k.value}</span>
              <span className={css.unit}>{k.unit}</span>
            </div>
          </div>
        ))}
      </div>

      <div className={css.grid2}>
        <ChartCard title="CPU usage" legend="· %">
          {isLoading ? (
            <Skeleton height={170} />
          ) : (
            <TimeChart area height={170} title="CPU usage" unit="%" data={line(s?.cpu, "CPU", pal.accent)} />
          )}
        </ChartCard>

        <ChartCard title="Memory" legend={<LegendItem color="var(--info)" label="Working set MB" />}>
          {isLoading ? (
            <Skeleton height={170} />
          ) : (
            <TimeChart
              area
              height={170}
              title="Memory, working set"
              unit=" MB"
              data={line(s?.memory, "Working set", pal.info, bytesToMb)}
            />
          )}
        </ChartCard>

        {hasGc && (
          <ChartCard
            title="GC collections per minute"
            legend={
              <>
                <LegendItem color="var(--info)" label="Gen 0" />
                <LegendItem color="var(--warn)" label="Gen 1" />
                <LegendItem color="var(--err)" label="Gen 2" />
              </>
            }
          >
            <TimeChart
              height={170}
              title="GC collections per minute"
              data={lines([
                { points: s?.gcGen0, name: "Gen 0", color: pal.info },
                { points: s?.gcGen1, name: "Gen 1", color: pal.warn },
                { points: s?.gcGen2, name: "Gen 2", color: pal.err },
              ])}
            />
          </ChartCard>
        )}

        {hasThreadPool && (
          <ChartCard
            title="ThreadPool (available)"
            legend={
              <>
                <LegendItem color="var(--accent-2)" label="Worker" />
                <LegendItem color="var(--info)" label="Completion port" />
              </>
            }
          >
            <TimeChart
              height={170}
              title="ThreadPool threads available"
              data={lines([
                { points: s?.threadpoolAvailableWorker, name: "Worker", color: pal.accent2 },
                { points: s?.threadpoolAvailableIo, name: "IO", color: pal.info },
              ])}
            />
          </ChartCard>
        )}

        {hasEventLoop && (
          <ChartCard
            title="Event loop delay"
            legend={
              <>
                <LegendItem color="var(--info)" label="Average ms" />
                <LegendItem color="var(--warn)" label="p99 ms" />
              </>
            }
          >
            <TimeChart
              height={170}
              title="Event loop delay"
              unit=" ms"
              data={lines([
                { points: s?.eventLoopDelay, name: "Average", color: pal.info },
                { points: s?.eventLoopDelayP99, name: "p99", color: pal.warn },
              ])}
            />
          </ChartCard>
        )}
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
    <Card className={css.chartCardBox}>
      <div className={css.chartCardRow}>
        <span className={css.chartCardTitle}>{title}</span>
        <div className={`mono ${css.chartCardLegend}`}>{legend}</div>
      </div>
      {children}
    </Card>
  );
}
