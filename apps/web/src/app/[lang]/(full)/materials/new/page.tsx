import { Suspense } from "react";
import Link from "next/link";
import { ChevronLeftIcon } from "@/components/icons";
import { BuyersSkeleton } from "@/components/buyers/BuyerStates";
import { MaterialForm } from "@/components/materials/MaterialForm";
import type { UomDto } from "@/components/boms/BomStates";
import { apiFetch } from "@/lib/api";
import { getDict, type Lang } from "@/lib/i18n/getDict";

/** Streaming child: the UOM reference fetch sits inside the Suspense boundary. */
async function NewMaterialForm({ lang }: { lang: Lang }) {
  const uoms = await apiFetch<UomDto[]>("/pdm/uoms");
  return <MaterialForm lang={lang} dict={getDict(lang)} uoms={uoms.data} />;
}

export default async function NewMaterialPage({ params }: { params: Promise<{ lang: Lang }> }) {
  const { lang } = await params;
  const dict = getDict(lang);
  const d = dict.materials;

  return (
    <div className="flex flex-col gap-6">
      <div>
        <Link
          href={`/${lang}/materials`}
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
        <NewMaterialForm lang={lang} />
      </Suspense>
    </div>
  );
}
