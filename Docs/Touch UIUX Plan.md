# **XONIT 3.0 — Touch-First UI/UX Transformation Plan**

**Goal:** Transform XONIT into a premium, touch-first supermarket POS system where every major operation can be completed comfortably using a touchscreen, without requiring a keyboard or mouse.

This should not simply be the existing desktop interface with larger buttons. We should redesign the entire user experience around touch interaction.

Recommended direction: Touch-first, keyboard-compatible

## **1. Core UI/UX Design Principles**

The interface must follow these principles:

1. **Touch-first:** Every primary action must be accessible by touch.
2. **Large interaction targets:** Buttons and controls must be easy to tap accurately.
3. **Minimal typing:** Use product search, category selection, numeric keypads and on-screen keyboards.
4. **Fast checkout:** Common sales operations should require as few taps as possible.
5. **Clear visual hierarchy:** Cashiers should immediately understand what to do next.
6. **Consistent navigation:** Similar screens must use consistent layouts and controls.
7. **Keyboard compatibility:** Physical keyboard and barcode scanner workflows must continue working.
8. **No unnecessary complexity:** Hide advanced features until they are needed.

## **2. Touchscreen Design Standards**

Use these as the initial design system requirements.

| Element                  | Recommended specification |
| ------------------------ | ------------------------- |
| Minimum touch target     | 48 × 48 px                |
| Primary POS buttons      | 64–80 px high             |
| Product cards            | 110–150 px wide           |
| Navigation buttons       | 60–72 px high             |
| Input fields             | 52–60 px high             |
| Dialog buttons           | 56–64 px high             |
| Spacing between controls | 8–16 px                   |
| Corner radius            | 8–14 px                   |

**Supported display targets:**

- 1366 × 768 — minimum supported layout.
- 1600 × 900 — recommended.
- 1920 × 1080 — ideal.
- 1280 × 1024 — portrait-independent legacy support.

The layout must adapt to different screen resolutions and Windows display scaling settings.

## **3. Main POS Screen — Complete Redesign**

Highest priority

The POS screen is the most important part of XONIT. Cashiers should spend most of their working time here.

[Queek — WhatsApp AI for Commerce + Merchant OS](https://images.openai.com/static-rsc-4/2-veoo9QwNE7692f9YHXGGWTHUDTlwQUDiBxOc-l7bChxEsnrkckc7uE1MKiAVI3lE1sYEJ8zoSdbYbR0Tcw1g10OPxKqYvqQdhaJS5ltZTeBaFlsjfIkMe2nt1oR_cCZaO7J9QFpsYI4vQYMHLOObIfA-UsVKMgF5uhwsV-xaw?purpose=inline)

[queek.com.ng](https://queek.com.ng/pos?utm_source=chatgpt.com)

### **Recommended layout**

**XONIT POS**

Touch layout concept

**Products**

Search / Scan

Search product or scan barcode...

Beverages

Grocery

Dairy

Snacks

Household

Personal Care

Milk 1L

Tap to add

Bread

Tap to add

Sugar 1kg

Tap to add

Rice 1kg

Tap to add

Water 1L

Tap to add

Biscuits

Tap to add

**Current Sale**

3 items

Milk × 1

Bread × 1

Sugar × 1

Total

# **Rs. 850**

**CHARGE**

**HOLD**

**CLEAR**

Illustrative layout only — not a final screen specification.

### **POS screen components**

**Left / main area**

- Search and barcode input.
- Large category tiles.
- Product cards with image, name and price.
- Quick-access favourite products.
- Product pagination.
- Clear category navigation.

**Right / checkout panel**

- Current cart.
- Large quantity controls.
- Remove item.
- Discount and price override actions.
- Subtotal, discount and final total.
- Large Charge, Hold and Clear buttons.

**Important:** The cart should remain visible while browsing products.

## **4. Touch-Optimized Screen Modules**

### **A. Payment Screen**

[OVVI POS: All in one point of sale systems for retail stores](https://images.openai.com/static-rsc-4/a8wkXo04XcE66KbtuMi1kc9qZ0rLopFdgA3tysCEPmK5S_lgbEiytNHkVmkk9dEwqIlAlzhkxAVfIIp7li_sS4lnNVI5OU-jmkv5ZFeilPwBhlmd132MUDVblTJhSNA4kVwor89S8ghV-sIuSfQZ6TwajYfUNebpWPr8AB8jpy0?purpose=inline)

[floridapayments.com](https://floridapayments.com/point-of-sale-systems-and-software/ovvi-pos-systems/?srsltid=AfmBOopZxpihQvgdd4QT9wFntgvru4fhO7Mj20tRtq5TAb2SIBCg50_K\&utm_source=chatgpt.com)

Design a dedicated payment screen with:

- Large Cash, Card and Other Payment buttons.
- Split payment support.
- Large numeric keypad.
- Amount received input.
- Automatically calculated change.
- Confirm payment button.
- Cancel and return buttons.

Avoid requiring the cashier to type payment amounts using a physical keyboard.

### **B. Product Management**

[The Official Hardware Fulfilment Partner for Wollette — Pos-Hardware Ltd](https://images.openai.com/static-rsc-4/3V3_TRECYqFugxVISXiruvT7MJTFUu1inMyBepa0Fcm897si66T1GY7Bg-lPuFxPYWxF14oftZr1vPMvkloCOo5FqcIZ2uEwGnRmQJM09y_yvLvWVe8SUykxt8sHedHn7ovmXcd3Ey2AMg3itQJHKrXiCNyY8-7nFaSiY2eCBU0?purpose=inline)

[pos-hardware.co.uk](https://www.pos-hardware.co.uk/pages/wollette-hardware-fulfillment-partner?utm_source=chatgpt.com)

- Large product list rows.
- Touch-friendly product search.
- Category filters.
- Add/Edit Product wizard.
- Barcode scanning.
- Large stock and price fields.
- On-screen numeric keypad.
- Clear stock status indicators.

### **C. Inventory & Stock Management**

[Beranda - StokInApp](https://images.openai.com/static-rsc-4/eZi0Ugm5RhAn0yuToexwX7eFGP0aCKNYExOh3AO0AH2vfzE6V7yVxUEDia77_jeBCMBa8Efl5qdsOut3SdOv7MMydxS66bwEORS-MZJprGTOyCIXo-zllT4P60Rarzpw8cyrOk4cufXtWlnB7JcEpV_VaArO7F-3E7UUuH4941g?purpose=inline)

[stokinapp.store](https://stokinapp.store/?utm_source=chatgpt.com)

Create separate touch-friendly workspaces for:

- Stock receiving.
- Goods received notes.
- Stock adjustments.
- Stock counting.
- Expiry management.
- Stock transfers where applicable.
- Low-stock alerts.

### **D. Promotions & Discounts**

[Boost Sales with Customisable Promotions | StoreHub](https://images.openai.com/static-rsc-4/_4nM2NhonM-AziMwLjemRDUMLwio2bRKnhd0v6SDoutHPAWei_CDqiaFE-3UW3pAN8SiXfDc2H195Ce2gFn4BehdJn2dwmTWI3fq6jL4yzphEyqx-1nlLk02mEgfZf8IY1p1et8jLjEeYSrpf4b3_98zKVRaAoXMhlO3ICmVhhc?purpose=inline)

[storehub.com](https://www.storehub.com/my/customisable-promotions?utm_source=chatgpt.com)

Use visual promotion cards rather than complicated forms.

Examples:

- Buy 2 Get 1 Free.
- 10% Discount.
- Quantity-based offers.
- Product bundle offers.
- Time-based promotions.

A promotion creation wizard should guide users step by step.

### **E. Cash Management**

[Joey Morgan — Product Designer](https://images.openai.com/static-rsc-4/knQr9xMxH8QbqO_j69BSczPg68gMKPu5r3uAhjBgvsQkH6NrqR109KILX0zkLuTfrDh1lo-Q0llgAcr7ZL-VP4hTylmRsRxFJgiYxMaqYXmgyyy2lYRxdp5QgFgJFN3mkF6V0eAOWCYmbSq82LuhUtTdmaJczza9Sx21bduyXNM?purpose=inline)

[kjoeymorgan.com](https://kjoeymorgan.com/?utm_source=chatgpt.com)

- Open cash session.
- Cash in / cash out.
- Cash denomination counter.
- Cash reconciliation.
- Expected versus actual cash.
- Session closing confirmation.

### **F. Reports & Dashboard**

[SuperMarket POS | Sri Lankan Supermarket Billing, Stock & Accounting System](https://images.openai.com/static-rsc-4/WT3HbKyB1EDVqtrvLFfN-L8UAkyEcd5DY4F2klVDEHkluH8_arHkP-IOFqwrJjQhrkA4hS1wZku9ag00O4lJraL8XAMd3wWiJueBlGneAxWR2kEirJSNqM_2WvMe4kqejezfvY1_dtTNTRceMlG3tUDlxx0BuALOwJPPQXU9NGs?purpose=inline)

[bizsenselk.com](https://www.bizsenselk.com/apps/Retail-store/?utm_source=chatgpt.com)

Use large KPI cards, readable charts and simple date filters.

Prioritize:

- Today's sales.
- Gross profit.
- Transaction count.
- Average bill value.
- Best-selling products.
- Low-stock products.
- Cashier performance.
- Promotion performance.

## **5. Global Touch Interaction System**

This is essential. Don't implement touch controls separately in every form.

Create a reusable UI component library.

| Component           | Purpose                       |
| ------------------- | ----------------------------- |
| `TouchButton`       | Large reusable action buttons |
| `TouchIconButton`   | Icon-based touch actions      |
| `TouchTextBox`      | Touch-friendly input fields   |
| `TouchNumericPad`   | Numeric input                 |
| `TouchKeyboard`     | On-screen text keyboard       |
| `TouchDialog`       | Large touch-friendly dialogs  |
| `TouchProductCard`  | Product selection             |
| `TouchCategoryTile` | Category navigation           |
| `TouchCartItem`     | Cart item controls            |
| `TouchStepper`      | Quantity adjustment           |
| `TouchTabs`         | Touch-friendly navigation     |
| `TouchToast`        | Clear feedback messages       |
| `TouchLoading`      | Loading and processing states |

Every component should support:

- Normal state.
- Pressed state.
- Disabled state.
- Focus state.
- Loading state where applicable.

## **6. On-Screen Keyboard & Numeric Input**

This is particularly important for Windows touchscreen devices.

Build two dedicated input systems.

**Numeric keypad**

Use for:

- Quantity.
- Price.
- Discount.
- Cash received.
- Stock adjustments.

**Full on-screen keyboard**

Use for:

- Product names.
- Customer names.
- Product search.
- Supplier details.
- General text input.

The on-screen keyboard should appear only when required and must not cover the active input field or important actions.

Also support Windows touch keyboard integration where appropriate.

## **7. Navigation Redesign**

Use a consistent navigation structure.

**XONIT**

Premium UI

POS

Products

Inventory

Purchasing

Promotions

Cash

Reports

Security

Settings

Navigation rules:

- Large, persistent navigation.
- Clear icons and labels.
- Highlight current module.
- Avoid nested menus where possible.
- Keep POS accessible from every major workspace.
- Use role-based visibility for restricted modules.

## **8. Visual Design System**

My recommendation is to keep XONIT's identity premium, clean and professional.

**Recommended visual direction**

Charcoal

White

Success

Accent

- Clean light workspace.
- Dark charcoal navigation.
- Green for successful operations.
- Amber for warnings.
- Red for destructive or critical actions.
- Consistent typography and iconography.
- Minimal shadows and restrained borders.

Avoid excessive gradients, tiny text, crowded layouts and unnecessary animations.

## **9. Technical Implementation Requirements**

Assuming the existing XONIT WinForms architecture is retained, build the touch UI as a reusable presentation layer rather than scattering custom sizing logic throughout existing forms.

**Recommended implementation:**

- Use DPI-aware layouts and responsive containers.
- Use reusable custom UserControls.
- Use `TableLayoutPanel` and `FlowLayoutPanel` where appropriate.
- Use double buffering to reduce flicker.
- Use asynchronous data loading.
- Keep business logic outside UI controls.
- Use centralized theme and design tokens.
- Support Windows 100%, 125%, 150% and 200% scaling.
- Avoid fixed coordinates for primary layouts.
- Ensure all controls have appropriate focus and keyboard behavior.
- Test with actual touchscreen hardware.

For a major visual transformation, evaluate whether the current WinForms UI can achieve the desired quality. If not, consider a dedicated modern presentation layer while preserving the existing business logic and database.

## **10. Coding-Agent Implementation Roadmap**

Do not ask the coding agent to redesign every screen in one prompt. Work in controlled phases.

1. **Phase 1 — UI Audit & Design Foundation**

   Inspect all existing forms, user controls, navigation and screen sizes. Create the touch design system, spacing rules, typography, colors and component specifications.
2. **Phase 2 — Reusable Touch Components**

   Implement touch buttons, input fields, dialogs, numeric keypad, keyboard, product cards and navigation components.
3. **Phase 3 — Main POS Redesign**

   Redesign product browsing, cart, quantity changes, discounts, held bills and checkout.
4. **Phase 4 — Payment Experience**

   Implement cash, card, split payment, change calculation and payment confirmation screens.
5. **Phase 5 — Management Modules**

   Redesign products, inventory, purchasing, promotions and cash management.
6. **Phase 6 — Dashboard & Advanced Modules**

   Redesign reports, security, approvals, settings and hardware diagnostics.
7. **Phase 7 — Touchscreen QA**

   Test on real touch displays, different resolutions, Windows scaling, long-running sessions and keyboard/scanner compatibility.

## **11. Acceptance Criteria — When Is It Truly Touch-First?**

The transformation is complete only when:

- A cashier can complete a normal sale without using a mouse.
- A cashier can complete a normal sale without using a physical keyboard.
- Barcode scanners work without interrupting touch workflows.
- All critical buttons have comfortable touch targets.
- No important controls are hidden behind small menus.
- Payment and confirmation dialogs are touch-friendly.
- Product management can be performed using touch.
- All major modules work at supported screen resolutions.
- No dialogs appear partially off-screen.
- Touch and keyboard workflows work together correctly.

## **12. Recommended Development Priority**

My strongest recommendation is **not to redesign all modules equally**.

| Priority | Module                     | Importance |
| -------- | -------------------------- | ---------- |
| 1        | POS & Checkout             | Critical   |
| 2        | Payment                    | Critical   |
| 3        | Product Search & Selection | Critical   |
| 4        | Inventory & Purchasing     | High       |
| 5        | Cash Management            | High       |
| 6        | Promotions                 | High       |
| 7        | Reports                    | Medium     |
| 8        | Settings & Administration  | Medium     |

**Final product vision:** XONIT should feel like a purpose-built supermarket touchscreen terminal, not an ordinary Windows business application enlarged for touch.

The next step should be to create a detailed **XONIT Touch UI/UX Design System + Coding Agent Master Prompt**, then implement the reusable components before redesigning the POS screen.