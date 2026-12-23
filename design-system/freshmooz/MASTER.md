# FreshMooz design standard

Use the deployed production storefront and Admin as the visual reference. Preserve existing FreshMooz and Standard Paneer Gurugram identity, imagery, copy and approved behavior. Check existing page guidance for specific exceptions.

## Typography and tokens

| Area | Font | Colors |
| --- | --- | --- |
| Storefront | Manrope, system-ui, sans-serif | Use the semantic tokens in `frontend/freshmooz-web/src/app/globals.css`. Primary `#254F3D`, strong green `#173628`, cream page `#FBF8F1`, white surface and warm border `#DDD4C4`. |
| Admin | Inter with its existing fallback | White surfaces, slate text and borders, green `#6FAF3D` for primary actions and blue `#2B7CBF` for links and existing invoice actions. Keep the existing status badge colors and labels. |

Use the existing spacing, type, radius and shadow scales. Use tabular numerals for quantities and amounts. Keep the Manrope CSS family and packaged font URLs stable across HTML and CSS. Keep Admin Inter independent.

## Components and responsive layout

- Use existing containers, fields, badges, tables, menus and focus states. Preserve keyboard operation, visible labels and loading or disabled states.
- Give screens one clearly emphasized primary action. Keep secondary actions compact with the same borders, padding and radii as existing controls. Keep comfortable touch targets on mobile.
- Keep desktop order and product tables dense enough to scan. Wrap long names, place row actions together and prioritize status, amount and the next action on narrow screens. Use order cards on mobile and keep cancellation details in context. Avoid page overflow and routine sideways scrolling.
- Use visible column headers and a 60–72 px target for routine desktop Orders rows. Use a separate card list below the desktop breakpoint. Keep clickable order numbers, compact action buttons and a labelled three-dot menu. Indicate status with badges. Avoid coloring entire rows.
- Place Add and Edit forms in a labelled dialog. Keep one scrollable form area at narrow widths, visible validation and clear Save and Close actions. Use confirmation for state changes and destructive actions. Explain why choices are disabled.
- Use the native modal focus and Escape behavior for order actions. Use a 20 px semibold title, a separate order reference, a labelled close icon, permanent field labels and a right-aligned footer. Target a 480–520 px width and keep the form scrollable on smaller screens.
- Use compact, content-sized order sections and connected progress steps with recorded dates. Label original totals, adjustments, payments and refunds separately. Show Indian rupee formatting and distinguish included GST from a charge. For verified payments, show only recorded method, gateway, date and reference information. Mask delivery numbers on customer-facing summaries.
- Group supporting controls behind existing disclosure patterns. Keep packing, payment recovery and fulfillment discoverable. Keep financial and inventory logic out of presentation components.
- Show one checkout tax disclosure alongside the delivery charge and payable total. Preserve statutory documents and historical amounts.
- Admin Order Details uses a breadcrumb, status badges and one contextual action with a secondary menu. Use a 65/35 grid for items and activity next to customer, delivery and payment details, then stack at smaller widths. Use 16–18 px left-aligned card titles. Keep order pages outside the landing-page stylesheet scope.
- Use effective cancellation and refund badges without rewriting recorded fulfillment. List filters and actions follow the same statuses. Keep cancellation and refund workflows in labelled dialogs and distinguish an internal refund queue from provider processing.
- Keep payment recovery inline with normal checkout. Show one retry action with the latest verified payable amount. Use Check Status and Get Help when payment is uncertain and keep internal references out of customer summaries.
- Format whole rupees without decimal places and fractional amounts with both paise digits. Use singular item labels for a quantity of one. Use only delivery terms provided by the current PIN configuration in announcements.

## Design tools

Use 21st.dev MCP selectively for a specific interaction or responsive component pattern when available. Apply the existing brand and components. Use ui-ux-pro-max for targeted responsive and accessibility checks, ui-styling for existing Tailwind patterns, and design-system for token and component consistency. Skip tools that add no value to the scoped change. Follow task-specific limits on browser checks, screenshots and tool calls.
