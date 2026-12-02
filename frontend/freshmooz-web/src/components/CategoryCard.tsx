import RuixenCard from '@/components/ruixen-card-01'
import type { StorefrontCategory, StorefrontProduct } from '@/lib/storefront'

export default function CategoryCard({ category, product }: { category: StorefrontCategory; product?: StorefrontProduct }) {
  return (
    <RuixenCard
      title={category.name}
      subtitle={category.description}
      image={product?.primaryImageUrl}
      imageAlt={product?.name ?? ''}
      href={category.href}
    />
  )
}
