# Build plan

## Phases
1. **Foundation (built):** project structure, Docker, database, login, password reset, staff invites, organisation isolation, app layout
2. **Contacts (built):** contact hub, timeline, notes, tags, import and export. Registrations, attendance and deals join the contact record in phases 4 to 6.
3. **Events:** wizard, page builder, forms, public pages, templates, image upload, onboarding
4. **Registrations:** capacity, waitlist, confirmation emails, reminders, check-in
5. **Follow-up:** scoring, campaigns, smart timing, no-show recovery
6. **Revenue:** handoff, pipeline, ROI, reports, dashboard
7. **Launch:** the PRD's launch checklist, then Railway test and live

## Agreed changes to the PRD
- **Stack:** ASP.NET Core only, without Express. ClosedXML and CsvHelper replace SheetJS.
- **Consent:** marketing opt-in is separate from the booking consent. Unsubscribes are recorded. Imported contacts cannot be sent campaigns until the user confirms they have permission to email them.
- **Warmth:** the PRD's points are unchanged, but staff can add any attendee to the Close Event handoff.
- **Colours:** darker gradient stops (`#047857`, `#0E7490`, `#4F46E5`) for buttons and links, to meet WCAG AA. The original gradient is for decoration.
- **Ticket revenue:** the price is stored on each registration, so later price changes do not alter past revenue.
- **Waitlist:** an offered place has its own status and expiry, and is held for 24 hours or until the event starts, whichever is sooner.
- **No-shows:** recovery emails go only to people staff marked as no-shows, and only if a future date exists.
- **Added:** password reset, invite acceptance, image upload, and a feedback form for the thank-you email.
