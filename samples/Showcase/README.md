# Showcase

A small order desk drawn with **WebLogic.UIKit**: 16 themes in light and dark, on a real CL.WebLogic site. Run it with
`dotnet run --project samples/Showcase` (http://localhost:5090). There is nothing to install. The shop needs no account; the account
pages have two made-up people, `ada` (an admin) and `ben`, both with the password `harbour-demo-password`. Accounts are
kept in memory and exist only in a Development run (`dotnet run` is one).
The shop is one JSON file under `data/shop`; delete it to start over.

## What to try

| Do this | It shows |
|---|---|
| Choose a theme, a size or light/dark at the top | A visitor's look in a cookie, written into the page by the server (`Looks/`): right from the first paint, and without JavaScript too |
| Save an empty order, then one for a Sunday with the van | Rules checked in the browser from the server's own schema, then again on the server, with errors next to the fields (`Forms/`) |
| Switch on "Wrap it as a gift", add products, drop a large PDF | Conditional fields, repeating rows, uploads in parts (`[WebFile(InParts = true)]`) with progress, pause and resume, checked by their bytes |
| Open the order board and pull an order to another column | Drag and drop with ids; the server can say no, and other windows follow |
| Open the Desk in two windows | The server side of drag order, a drop zone and image editor, a signature field and a note that reaches every window (`Pages/DeskPages.cs`) |
| Open Smart home in two windows | Round dials, sliding choices, live values and widgets that fold, move and close, saved on the server |
| Open News on the Menus page; look at Controls and Charts | Menu panels with pictures, fetched as HTML when opened; every control and reading; every chart |
| Go through the Welcome guide | One question at a time, with names, postcodes and free times looked up on the server |
| Use the tabs, search, sorting and pages of the order list | Ordinary links and addresses, changed without a reload |
| Tick orders and mark them as paid; delete one from its menu | A form over table rows, actions with a question first, messages |
| Open two windows and change an order in one | Realtime: the other window's "What happened" follows |
| Change something under Settings | Controls that save at once, and go back when the server says no |
| Set up the shop | A wizard with protected steps |
| Press Ctrl+K | Search for pages and actions |
| Sign in as `ada`; add a passkey, set up two-factor, sign out and come back with a code, a recovery code or the passkey | Sign-in in the kit's markup (`Accounts/`). Passkeys need `http://localhost:5090`, not an IP address |
| Sign in through the practice provider | External sign-in with a stand-in provider on this site, so nothing outside is needed |
| Open Connected apps, connect the delivery planner, then disconnect it | What the identity provider and external logins connected to an account, and taking it back |
| As `ada`, turn maintenance on and open the site in a private window | 503 with the themed page; admins and the sign-in steps stay open |
| Turn JavaScript off | Everything but the instant settings still works |

## Layout

| Folder | Contents |
|---|---|
| `Application/` | Configuration and registration |
| `Orders/` | The shop itself: orders, the JSON file, what happened |
| `Forms/`, `Pages/`, `Widgets/` | The site |
| `Looks/` | The themes a visitor can choose, and the cookie |
| `themes/showcase` | The site's own theme. Its parent is `weblogic-ui` |
| `themes/weblogic-ui`, `ui-kits/` | WebLogic.UIKit, copied in unchanged. Do not edit: run `npm run put -- <this folder>` in the kit's repository to update it |

The attached file is only checked, not kept; use an `IWebUploadSink` for that. Everybody who opens the site can change the
orders, so add accounts (see `StarterWebsite`) before you build something real on it.
