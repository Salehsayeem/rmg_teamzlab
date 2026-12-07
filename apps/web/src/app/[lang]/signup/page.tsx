import { notFound } from "next/navigation";
import { SignupForm } from "@/components/auth/SignupForm";
import { getDict, isLang } from "@/lib/i18n/getDict";

/** BlankLayout screen (per ui-direction.md checklist): no shell, centered card. */
export default async function SignupPage({ params }: { params: Promise<{ lang: string }> }) {
  const { lang } = await params;
  if (!isLang(lang)) notFound();

  return <SignupForm lang={lang} dict={getDict(lang)} />;
}
