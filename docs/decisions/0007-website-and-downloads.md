# 7. A static page on Vercel, downloads on GitHub

Status: accepted, 2026-12-22

## Decision

- **One HTML page**, one stylesheet and one small script, in `site/`. Nothing to build.
- **Downloads are GitHub Releases.** The page links to the newest one.
- The page puts the right download first on a phone, and shows a QR code of itself on a
  laptop.

## Rejected

| Option | Why not | What would change our mind |
|---|---|---|
| Next.js or another framework | One page with no data. It would add hundreds of packages to keep updated | Accounts, a blog or many pages |
| Files on Vercel | Free bandwidth is limited, and the `.exe` alone is 62 MB | Nothing |
| Google Play | Costs a one-time fee and needs a review | Many users, or Android's new rules reaching India |
| Paid certificate for the `.exe` | A yearly cost for a free project | Many users being put off by the warning |

## Consequences

- **Windows shows a "protected your PC" warning** the first time, because the `.exe` is not
  signed. The website explains it.
- **Android asks before installing**, because the app is not from the Play Store. Google has
  also begun to require that developers register, starting with Brazil, Indonesia, Singapore
  and Thailand in September 2026 and more countries in 2027.
- The `.apk` is signed with a private key that is not in this repository. Updates must be
  signed with the same key, or phones will refuse them. **Losing it means every user has to
  uninstall and start again.**
