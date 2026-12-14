import { useRole, useSaveSearchSettings, useSearchSettings } from "../lib/hooks";
import { Card, ProblemBanner, Skeleton } from "./ui";

// Whether the app's request and response bodies can be found with Search. Off keeps them out of the
// search index; they are still stored and shown in a request's details.
export function BodySearchCard({ appId }: { appId: string }) {
  const { data, isLoading, error, refetch } = useSearchSettings(appId);
  const save = useSaveSearchSettings(appId);
  const { canEdit } = useRole();

  return (
    <Card style={{ padding: "6px 18px 16px", marginBottom: 14 }}>
      <div style={{ padding: "14px 0", borderBottom: "1px solid var(--border)" }}>
        <span style={{ fontSize: "var(--fs-sm)", fontWeight: "var(--fw-bold)" }}>Search</span>
      </div>
      {isLoading ? (
        <Skeleton height={60} />
      ) : error ? (
        <ProblemBanner error={error} onRetry={() => refetch()} />
      ) : data ? (
        <>
          <label
            style={{
              display: "flex",
              alignItems: "center",
              gap: 10,
              marginTop: 14,
              fontSize: "var(--fs-sm)",
              cursor: canEdit ? "pointer" : "default",
            }}
          >
            <input
              type="checkbox"
              checked={data.includeBodies}
              disabled={!canEdit || save.isPending}
              onChange={(e) => save.mutate(e.target.checked)}
            />
            Include request and response bodies in search
          </label>
          <p style={{ margin: "8px 0 0 26px", fontSize: "var(--fs-caption)", color: "var(--text-2)", lineHeight: 1.5 }}>
            When on, text in request and response bodies can be found with Search. If the bodies hold personal data and
            you do not need to search them, turn this off: bodies are still shown in a request's details, they just are
            not found by Search. The change applies to requests stored from now on.
          </p>
          {save.error && (
            <div style={{ marginTop: 10 }}>
              <ProblemBanner error={save.error} />
            </div>
          )}
        </>
      ) : null}
    </Card>
  );
}
