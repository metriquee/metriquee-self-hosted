import { useRole, useSaveSearchSettings, useSearchSettings } from "../lib/hooks";
import { Card, ProblemBanner, Skeleton } from "./ui";
import css from "./BodySearchCard.module.css";

// Whether the app's request and response bodies can be found with Search. Off keeps them out of the
// search index; they are still stored and shown in a request's details.
export function BodySearchCard({ appId }: { appId: string }) {
  const { data, isLoading, error, refetch } = useSearchSettings(appId);
  const save = useSaveSearchSettings(appId);
  const { canEdit } = useRole();

  return (
    <Card className={css.box}>
      <div className={css.box2}>
        <span className={css.search}>Search</span>
      </div>
      {isLoading ? (
        <Skeleton height={60} />
      ) : error ? (
        <ProblemBanner error={error} onRetry={() => refetch()} />
      ) : data ? (
        <>
          <label className={css.label} style={{ cursor: canEdit ? "pointer" : "default" }}>
            <input
              type="checkbox"
              checked={data.includeBodies}
              disabled={!canEdit || save.isPending}
              onChange={(e) => save.mutate(e.target.checked)}
            />
            Include request and response bodies in search
          </label>
          <p className={css.text}>
            When on, text in request and response bodies can be found with Search. If the bodies hold personal data and
            you do not need to search them, turn this off: bodies are still shown in a request's details, they just are
            not found by Search. The change applies to requests stored from now on.
          </p>
          {save.error && (
            <div className={css.box3}>
              <ProblemBanner error={save.error} />
            </div>
          )}
        </>
      ) : null}
    </Card>
  );
}
