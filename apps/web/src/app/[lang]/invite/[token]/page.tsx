import { Suspense } from "react";
import { notFound } from "next/navigation";
import { InviteAcceptForm } from "@/components/auth/InviteAcceptForm";
import { getDict, isLang } from "@/lib/i18n/getDict";

/** Public invite-accept screen: blank layout outside the (full) shell, mirrors /[lang]/signup.
 *  The params await sits inside Suspense (cacheComponents — same pattern as the account page). */
export default function InviteAcceptPage({
  params,
}: {
  params: Promise<{ lang: string; token: string }>;
}) {
  return (
    <Suspense fallback={<div className="min-h-screen" />}>
      <InviteAcceptInner params={params} />
    </Suspense>
  );
}

async function InviteAcceptInner({
  params,
}: {
  params: Promise<{ lang: string; token: string }>;
}) {
  const { lang, token } = await params;
  if (!isLang(lang)) notFound();

  return <InviteAcceptForm lang={lang} dict={getDict(lang)} token={token} />;
}
