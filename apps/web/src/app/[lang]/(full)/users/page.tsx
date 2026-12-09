import { Suspense } from "react";
import Link from "next/link";
import { AlertIcon, InboxIcon, PlusIcon } from "@/components/icons";
import { BuyersSkeleton, EmptyState, ErrorState } from "@/components/buyers/BuyerStates";
import { InvitesCard, type InviteRow } from "@/components/users/InvitesCard";
import { UsersTable, type RoleRow, type UserRow } from "@/components/users/UsersTable";
import { apiFetch } from "@/lib/api";
import { can } from "@/lib/perm";
import { getDict, type Dict, type Lang } from "@/lib/i18n/getDict";

/** Streaming child: every runtime read (cookies, fetches) sits inside the Suspense boundary. */
async function UsersList({ lang, dict }: { lang: Lang; dict: Dict }) {
  const d = dict.users;
  if (!(await can("iam.user.read"))) {
    return (
      <div className="rounded-lg border border-border bg-card p-6 text-sm text-sidebar-foreground">
        {d.perm.viewHint}
      </div>
    );
  }
  const canManage = await can("iam.user.manage");

  let rows: UserRow[] = [];
  let roles: RoleRow[] = [];
  let invites: InviteRow[] = [];
  let failed = false;
  try {
    const [users, roleList, inviteList] = await Promise.all([
      apiFetch<UserRow[]>("/iam/users"),
      apiFetch<RoleRow[]>("/iam/roles"),
      // The invites endpoints gate on iam.user.manage; only fetch when allowed (a 403 would fail the page).
      canManage ? apiFetch<InviteRow[]>("/iam/invites") : Promise.resolve({ data: [] as InviteRow[] }),
    ]);
    rows = users.data;
    roles = roleList.data;
    invites = inviteList.data;
  } catch {
    // Only real fetch failures land here (cookies via can() ran before the try).
    failed = true;
  }

  if (failed) {
    return (
      <ErrorState
        title={d.states.error}
        body={d.states.errorBody}
        icon={<AlertIcon />}
        retryHref={`/${lang}/users`}
        retryLabel={d.states.retry}
      />
    );
  }

  if (rows.length === 0) {
    return (
      <div className="rounded-lg border border-border bg-card p-6">
        <EmptyState title={d.title} body={d.subtitle} icon={<InboxIcon />} />
      </div>
    );
  }

  return (
    <div className="flex flex-col gap-4">
      {canManage && (
        <div className="flex justify-end">
          <Link
            href={`/${lang}/users/new`}
            className="flex h-10 items-center gap-2 rounded-lg bg-primary px-4 text-sm font-medium text-primary-foreground transition-colors hover:bg-primary/90 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
          >
            <PlusIcon />
            {d.newUser}
          </Link>
        </div>
      )}
      {canManage && <InvitesCard lang={lang} dict={dict} invites={invites} roles={roles} />}
      <UsersTable dict={dict} users={rows} roles={roles} canManage={canManage} />
    </div>
  );
}

export default async function UsersPage({ params }: { params: Promise<{ lang: Lang }> }) {
  const { lang } = await params;
  const dict = getDict(lang);
  const d = dict.users;

  return (
    <div className="flex flex-col gap-6">
      <header>
        <h1 className="text-xl font-semibold tracking-tight">{d.title}</h1>
        <p className="mt-1 text-sm text-sidebar-foreground">{d.subtitle}</p>
      </header>
      <Suspense fallback={<BuyersSkeleton label={d.states.loading} />}>
        <UsersList lang={lang} dict={dict} />
      </Suspense>
    </div>
  );
}
