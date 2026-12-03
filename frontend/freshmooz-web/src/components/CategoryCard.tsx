import RuixenCard from '@/components/ruixen-card-01'
import type { StorefrontCategory } from '@/lib/api'
import { categoryHref } from '@/lib/storefront'

export default function CategoryCard({ category }: { category: StorefrontCategory }) {
  return (
    <RuixenCard
      title={category.name}
      subtitle={category.description ?? ''}
      image={category.primaryImageUrl ?? undefined}
      imageAlt=""
      href={categoryHref(category.slug)}
    />
  )
}
