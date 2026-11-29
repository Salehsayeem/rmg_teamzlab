import { Suspense } from "react";
import Link from "next/link";
import { ChevronLeftIcon } from "@/components/icons";
import { BuyersSkeleton } from "@/components/buyers/BuyerStates";
import { UserForm } from "@/components/users/UserForm";
import { apiFetch } from "@/lib/api";
import { getDict, type Lang } from "@/lib/i18n/getDict";

/** Streaming child: the roles reference fetch sits inside the Suspense boundary. */
async function NewUserForm({ lang }: { lang: Lang }) {
  const roles = await apiFetch<{ id: string; code: string }[]>("/iam/roles");
  return <UserForm lang={lang} dict={getDict(lang)} roles={roles.data} />;
}

export default async function NewUserPage({ params }: { params: Promise<{ lang: Lang }> }) {
  const { lang } = await params;
  const dict = getDict(lang);
  const d = dict.users;

  return (
    <div className="flex flex-col gap-6">
      <div>
        <Link
          href={`/${lang}/users`}
          className="inline-flex h-10 items-center gap-1.5 rounded-lg text-sm font-medium text-sidebar-foreground transition-colors hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
        >
          <ChevronLeftIcon />
          {d.back}
        </Link>
      </div>
      <header>
        <h1 className="text-xl font-semibold tracking-tight">{d.form.title}</h1>
        <p className="mt-1 text-sm text-sidebar-foreground">{d.form.subtitle}</p>
      </header>
      <Suspense fallback={<BuyersSkeleton label={d.states.loading} />}>
        <NewUserForm lang={lang} />
      </Suspense>
    </div>
  );
}
