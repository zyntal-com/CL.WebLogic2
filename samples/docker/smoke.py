#!/usr/bin/env python3
"""
End-to-end smoke test for the WebLogic sample sites (Python standard library only).

  python smoke.py starter  http://localhost:5080 --mailpit http://localhost:8025 --admin-password ...
  python smoke.py miniblog http://localhost:5081 --admin-password ...   (also: CMS, sitemap, llms.txt, OpenID Connect)

It drives the sites the way a browser does: real forms (CSRF field, honeypot, signed timestamp),
cookies, redirects, e-mailed links (through Mailpit), TOTP codes, API keys, server-sent events.
Exits non-zero when any check fails.
"""
import argparse
import base64
import hashlib
import hmac
import html
import http.cookiejar
import json
import re
import secrets
import struct
import sys
import threading
import time
import urllib.error
import urllib.parse
import urllib.request

FAILURES = []


def check(name, condition, detail=""):
    print(("  ok   " if condition else "  FAIL ") + name + ("" if condition or not detail else f"  -- {detail}"))
    if not condition:
        FAILURES.append(name)
    return condition


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, *args, **kwargs):
        return None


class Response:
    def __init__(self, status, headers, body):
        self.status, self.headers, self.body = status, headers, body

    @property
    def text(self):
        return self.body.decode("utf-8", "replace")

    def json(self):
        return json.loads(self.body)

    @property
    def location(self):
        return self.headers.get("Location", "")


class Client:
    """A cookie-keeping client that does not follow redirects (so they can be checked)."""

    def __init__(self, base):
        self.base = base.rstrip("/")
        self.jar = http.cookiejar.CookieJar()
        self.opener = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(self.jar), NoRedirect())

    def request(self, method, path, data=None, headers=None, timeout=20):
        url = path if path.startswith("http") else self.base + path
        req = urllib.request.Request(url, data=data, method=method, headers=headers or {})
        try:
            with self.opener.open(req, timeout=timeout) as r:
                return Response(r.status, r.headers, r.read())
        except urllib.error.HTTPError as e:
            return Response(e.code, e.headers, e.read())

    def get(self, path, headers=None):
        return self.request("GET", path, headers=headers)

    def post(self, path, fields, headers=None):
        return self.request("POST", path, urllib.parse.urlencode(fields, doseq=True).encode(),
                            {"Content-Type": "application/x-www-form-urlencoded", **(headers or {})})

    def post_json(self, path, payload, headers=None, method="POST"):
        return self.request(method, path, json.dumps(payload).encode(), {"Content-Type": "application/json", **(headers or {})})

    def csrf(self):
        return self.get("/_weblogic/csrf").json()["token"]

    def follow(self, response, limit=5):
        while response.status in (301, 302, 303, 307, 308) and limit > 0:
            response, limit = self.get(response.location), limit - 1
        return response

    def submit(self, page, form_id, fields, action=None, body=None):
        """Loads the page (or uses `body`), keeps the form's hidden fields, waits out the anti-bot timer and posts."""
        body = body if body is not None else self.get(page).text
        match = re.search(r'<form id="wl-form-' + re.escape(form_id) + r'".*?</form>', body, re.S)
        if not match:
            raise AssertionError(f"form '{form_id}' not found on {page}")
        form = match.group(0)
        hidden = {html.unescape(n): html.unescape(v) for n, v in re.findall(r'<input type="hidden" name="([^"]+)" value="([^"]*)"', form)}
        if "__wl_ts" in hidden:
            time.sleep(2.2)  # Forms.MinSubmitSeconds
        target = action or html.unescape(re.search(r'action="([^"]*)"', form).group(1))
        return self.post(target, {**hidden, "__wl_hp": "", **fields})


def totp(secret, at=None):
    key = base64.b32decode(secret.replace(" ", "").upper() + "=" * (-len(secret) % 8))
    counter = struct.pack(">Q", int((at or time.time()) // 30))
    digest = hmac.new(key, counter, hashlib.sha1).digest()
    offset = digest[-1] & 0x0F
    return f"{(struct.unpack('>I', digest[offset:offset + 4])[0] & 0x7FFFFFFF) % 1_000_000:06d}"


def mailpit_link(mailpit, to, path):
    """The newest link to `path` in a message sent to `to` (waits for it)."""
    for _ in range(40):
        try:
            search = json.load(urllib.request.urlopen(f"{mailpit}/api/v1/search?query=" + urllib.parse.quote(f'to:"{to}"'), timeout=5))
            for message in search.get("messages", []):
                full = json.load(urllib.request.urlopen(f"{mailpit}/api/v1/message/{message['ID']}", timeout=5))
                found = re.search(r"https?://[^\s\"<>]+" + re.escape(path) + r"\?token=[^\s\"<>]+", full.get("Text", "") + full.get("HTML", ""))
                if found:
                    link = urllib.parse.urlparse(html.unescape(found.group(0)))
                    return link.path + "?" + link.query
        except OSError:
            pass
        time.sleep(0.5)
    return None


def read_sse(client, path, wanted, seconds, result):
    """Collects event types from an SSE stream until `wanted` arrives (runs in a thread)."""
    req = urllib.request.Request(client.base + path, headers={"Accept": "text/event-stream"})
    try:
        with client.opener.open(req, timeout=seconds) as stream:
            deadline = time.time() + seconds
            while time.time() < deadline:
                line = stream.readline().decode("utf-8", "replace").strip()
                if line.startswith("data: "):
                    event = json.loads(line[6:])
                    result.append(event)
                    if event.get("type") == wanted:
                        return
    except OSError as e:
        result.append({"type": "error", "data": str(e)})


def common(client, name, logout):
    print(f"[{name}] platform")
    home = client.get("/")
    check("home page renders", home.status == 200, home.status)
    csp = home.headers.get("Content-Security-Policy", "")
    check("CSP with nonce and strict-dynamic", "'nonce-" in csp and "'strict-dynamic'" in csp, csp)
    check("nosniff header", home.headers.get("X-Content-Type-Options") == "nosniff")
    check("no Server header", home.headers.get("Server") is None, home.headers.get("Server"))
    check("liveness probe", client.get("/_weblogic/health/live").status == 200)
    check("readiness probe", client.get("/_weblogic/health/ready").status == 200)
    check("theme templates are not served", client.get("/assets/templates/home.html").status == 404)
    check("path traversal is refused", client.get("/assets/..%2f..%2fappsettings.json").status in (400, 404))
    check("themed 404", client.get("/no-such-page").status == 404)
    anon_post = client.post(logout, {})
    check("POST without CSRF token is refused", anon_post.status == 403, anon_post.status)


def starter(args):
    c = Client(args.base)
    common(c, "starter", "/account/logout")
    user = "smoke" + secrets.token_hex(3)
    email = f"{user}@example.test"
    password = "Smoke-Test-Password-1"

    print("[starter] registration and e-mail verification")
    r = c.submit("/account/register", "register", {"UserName": user, "Email": email, "Password": password, "ConfirmPassword": password})
    check("register redirects to the account", r.status == 303 and r.location.startswith("/account"), f"{r.status} {r.location} {r.text[:300]}")
    check("account page shows the user", user in c.get("/account").text)
    if args.mailpit:
        link = mailpit_link(args.mailpit, email, "/account/verify-email")
        check("verification e-mail arrived", link is not None)
        if link:
            check("verification link confirms", "confirmed" in c.get(link).text)
            check("verification link works once", "invalid" in c.get(link).text)

    print("[starter] two-factor")
    setup = c.get("/account/two-factor/setup").text
    secret = re.search(r'<code class="user-select-all">([A-Z2-7]+)</code>', setup)
    check("enrollment shows a secret and QR", secret is not None and "data:image/png;base64," in setup)
    r = c.submit("/account/two-factor/setup", "two-factor-setup", {"Code": totp(secret.group(1))}, body=setup)
    codes = re.findall(r"<li><code>([^<]+)</code></li>", r.text)
    check("enrollment returns recovery codes", r.status == 200 and len(codes) >= 8, f"{r.status} {len(codes)}")

    c.post("/account/logout", {"__wl_csrf": c.csrf()})
    check("signed out", c.get("/account").status == 302)
    r = c.submit("/account/login", "login", {"Login": user, "Password": "wrong-password-xx"})
    check("wrong password is refused", r.status == 422 and "Wrong user name or password" in r.text, r.status)
    r = c.submit("/account/login", "login", {"Login": user, "Password": password, "RememberMe": "true"})
    check("password step asks for the second factor", r.status == 303 and r.location.startswith("/account/two-factor"), f"{r.status} {r.location}")
    check("not signed in before the second factor", c.get("/account").status == 302)
    r = c.submit("/account/recovery-code", "recovery-code", {"Code": codes[0]})
    check("recovery code completes sign-in", r.status == 303 and c.get("/account").status == 200, f"{r.status} {r.location}")
    session_cookie = next((k for k in c.jar if k.name.endswith("wl_sid")), None)
    check("remember me survives the second factor (persistent cookie)", session_cookie is not None and session_cookie.expires is not None)
    account = c.get("/account").text
    check("account page lists this device", "this browser" in account and "remembered" in account)

    print("[starter] API keys")
    r = c.submit("/account", "api-key", {"Name": "smoke", "Scopes": ["profile:read", "wall:write"], "ExpiresInDays": "1"}, action="/account/api-keys")
    key = re.search(r"(wl_[A-Za-z0-9_-]+)</code>", r.text)
    check("key is shown once", key is not None, r.text[:300])
    api = Client(args.base)
    me = api.get("/api/v1/me", {"X-Api-Key": key.group(1)})
    check("/api/v1/me with the key", me.status == 200 and me.json().get("name") == user, f"{me.status} {me.text[:200]}")
    check("/api/v1/me without a key is 401", api.get("/api/v1/me").status == 401)
    check("/api/v1/me with a session is 403 (keys only)", c.get("/api/v1/me").status == 403)

    print("[starter] realtime")
    events = []
    reader = threading.Thread(target=read_sse, args=(Client(args.base), "/_weblogic/realtime/sse", "starter.shout", 10, events))
    reader.start()
    time.sleep(1.0)
    posted = api.post_json("/api/v1/wall", {"text": "hello from smoke"}, {"X-Api-Key": key.group(1)})
    check("API post to the wall", posted.status == 202, f"{posted.status} {posted.text[:200]}")
    reader.join(12)
    shout = next((e for e in events if e.get("type") == "starter.shout"), None)
    check("SSE delivers the message to anonymous listeners", shout is not None and shout["data"]["text"] == "hello from smoke", events[:3])

    print("[starter] dashboard")
    token = c.csrf()
    layout = c.get("/_weblogic/dashboard/home").json()
    items = layout["items"] or []
    saved = c.post_json("/_weblogic/dashboard/home", {"version": layout["version"], "items": items + [{"widgetName": "clock", "zone": "main"}]}, {"X-CSRF-Token": token}, method="PUT")
    check("layout saves with a version", saved.status == 200 and saved.json()["version"] == layout["version"] + 1, f"{saved.status} {saved.text[:200]}")
    stale = c.post_json("/_weblogic/dashboard/home", {"version": layout["version"], "items": []}, {"X-CSRF-Token": token}, method="PUT")
    check("stale version is a conflict", stale.status == 409, stale.status)
    check("dashboard page renders widgets", 'data-wl-widget="clock"' in c.get("/dashboard").text)

    print("[starter] widget settings")
    current = c.get("/_weblogic/dashboard/home").json()
    with_note = c.post_json("/_weblogic/dashboard/home", {"version": current["version"], "items": current["items"] + [{"widgetName": "notes", "zone": "main"}]},
                            {"X-CSRF-Token": token}, method="PUT")
    note_id = next((i["instanceId"] for i in (with_note.json().get("items") or []) if i["widgetName"] == "notes"), None) if with_note.status == 200 else None
    check("note widget added to the dashboard", note_id is not None, f"{with_note.status} {with_note.text[:200]}")
    if note_id:
        saved_note = c.post_json(f"/_weblogic/widgets/notes/actions/save?instance={note_id}", {"text": "smoke note"}, {"X-CSRF-Token": token})
        check("note saves", saved_note.status == 200, f"{saved_note.status} {saved_note.text[:200]}")
        check("note is read back", "smoke note" in c.get(f"/_weblogic/widgets/notes?instance={note_id}").text)
        args.note_instance = note_id

    print("[starter] forms")
    bad = c.submit("/forms", "event-signup", {"Name": "", "Email": "nope"})
    check("invalid gallery post returns 422", bad.status == 422, bad.status)
    refused = c.submit("/forms", "event-signup", {"Name": "Ada", "Email": "ada@example.test", "Country": "dk", "Attendance": "in-person",
                                                  "Arrival": "2026-11-20", "Experience": "4"})
    check("the form needs the code of conduct accepted", refused.status == 422 and "Please accept the code of conduct." in refused.text, refused.status)
    good = c.submit("/forms", "event-signup", {"Name": "Ada", "Email": "ada@example.test", "Country": "dk", "Attendance": "in-person",
                                               "Arrival": "2026-11-20", "Experience": "4", "AcceptConduct": "true"})
    check("valid gallery post redirects", good.status == 303, f"{good.status} {good.text[:300]}")

    saved = c.post_json("/forms/preferences", {"newsletter": True}, {"X-CSRF-Token": c.csrf()})
    check("a switch saves at once", saved.status == 204, f"{saved.status} {saved.text[:200]}")
    check("and keeps its state", re.search(r'id="newsletter"[^>]* checked', c.get("/forms").text) is not None)
    check("a preference out of range is refused", c.post_json("/forms/preferences", {"textSize": 9}, {"X-CSRF-Token": c.csrf()}).status == 400)
    gallery = c.get("/forms").text
    check("forms and layout use the UI kit", 'class="btn btn-primary"' in gallery and "vendor/bootstrap/bootstrap.min.css" in gallery and '"name":"bootstrap5"' in gallery)

    print("[starter] caching")
    anon = Client(args.base)
    first = re.search(r"data-rendered-at>([^<]+)<", anon.get("/cache").text).group(1)
    second = re.search(r"data-rendered-at>([^<]+)<", anon.get("/cache").text).group(1)
    check("anonymous page comes from the output cache", first == second, f"{first} vs {second}")
    signed = re.search(r"data-rendered-at>([^<]+)<", c.get("/cache").text).group(1)
    check("signed-in visitors get a fresh render", signed != first)
    evicted = anon.request("POST", "/cache/evict", b"", {"X-CSRF-Token": anon.csrf()})
    check("tag eviction", evicted.status == 204, evicted.status)
    third = re.search(r"data-rendered-at>([^<]+)<", anon.get("/cache").text).group(1)
    check("evicted page renders again", third != first)

    if args.admin_password:
        print("[starter] operator")
        admin = Client(args.base)
        r = admin.submit("/account/login", "login", {"Login": "admin", "Password": args.admin_password})
        check("admin signs in", r.status == 303, f"{r.status} {r.text[:200]}")
        if getattr(args, "note_instance", None):
            others = admin.get(f"/_weblogic/widgets/notes?instance={args.note_instance}")
            check("another user cannot read the note", "smoke note" not in others.text, others.status)
        explorer = admin.get("/_weblogic/explorer.json")
        anonymous_explorer = Client(args.base).get("/_weblogic/explorer.json")
        check("explorer is closed to anonymous visitors", anonymous_explorer.status in (401, 404), anonymous_explorer.status)
        if explorer.status == 200:
            routes = explorer.json()["anonymousRoutes"]
            check("explorer lists the anonymous routes", "GET /" in routes and not any("/account/api-keys" in r for r in routes), routes)


def miniblog(args):
    c = Client(args.base)
    common(c, "miniblog", "/logout")
    print("[miniblog] reading")
    home = c.get("/").text
    posts = re.findall(r'href="(/posts/[a-z0-9-]+)"', home)
    check("home lists posts", len(posts) > 0)
    if posts:
        post = c.get(posts[0])
        check("post page renders markdown", post.status == 200 and "<article" in post.text, post.status)
    feed = c.get("/feed.xml")
    check("RSS feed", feed.status == 200 and "<rss" in feed.text and "xml" in feed.headers.get("Content-Type", ""), feed.status)
    seo(c, posts)
    check("tag page", c.get("/tags/weblogic").status == 200)
    check("admin requires sign-in", c.get("/admin").status == 302)

    if args.admin_password:
        print("[miniblog] admin plugin")
        r = c.submit("/login", "login", {"Login": "admin", "Password": args.admin_password})
        check("admin signs in", r.status == 303, f"{r.status} {r.text[:200]}")
        check("admin dashboard", c.get("/admin").status == 200)
        title = "Smoke post " + secrets.token_hex(3)
        r = c.submit("/admin/posts/new", "post-editor", {"Title": title, "Tags": "smoke, weblogic", "Body": "Hello **smoke**.\n\n<script>alert(1)</script>", "Published": "true"})
        check("post is created", r.status == 303, f"{r.status} {r.text[:300]}")
        check("new post shows on the cached home page", title in Client(args.base).get("/").text)
        slug = re.search(r'href="(/posts/smoke-post-[a-z0-9-]+)"', Client(args.base).get("/").text)
        if check("new post has a slug", slug is not None):
            body = Client(args.base).get(slug.group(1)).text
            check("markdown rendered and script removed", "<strong>smoke</strong>" in body and "<script>alert(1)</script>" not in body)
        cms(c, args)
        oidc(args)


def sitemap_urls(client):
    """Every <loc> in /sitemap.xml, following a sitemap index into its files."""
    first = client.get("/sitemap.xml")
    if "<sitemapindex" not in first.text:
        return first, re.findall(r"<loc>([^<]+)</loc>", first.text)
    urls = []
    for child in re.findall(r"<loc>([^<]+)</loc>", first.text):
        urls += re.findall(r"<loc>([^<]+)</loc>", client.get(urllib.parse.urlparse(child).path).text)
    return first, urls


def seo(c, posts):
    print("[miniblog] sitemap, robots, llms.txt")
    first, urls = sitemap_urls(c)
    check("sitemap answers", first.status == 200 and "xml" in first.headers.get("Content-Type", ""), first.status)
    check("sitemap is an index once there are more URLs than fit one file", "<sitemapindex" in first.text or len(urls) <= 3, len(urls))
    check("sitemap lists the posts", all(any(u.endswith(p) for u in urls) for p in posts[:3]), urls[:10])
    check("sitemap leaves out sign-in pages", not any(u.endswith("/login") for u in urls))
    gz = c.get("/sitemap.xml", {"Accept-Encoding": "gzip"})
    check("sitemap is gzipped on request", gz.headers.get("Content-Encoding") == "gzip", gz.headers.get("Content-Encoding"))
    robots = c.get("/robots.txt").text
    check("robots.txt names the sitemap", "Sitemap: " in robots and "/sitemap.xml" in robots, robots[:200])
    llms = c.get("/llms.txt")
    check("llms.txt lists the content", llms.status == 200 and llms.text.startswith("# ") and "/posts/" in llms.text, llms.text[:200])
    if posts:
        md = c.get(posts[0] + ".md")
        check("posts have a Markdown copy", md.status == 200 and "markdown" in md.headers.get("Content-Type", ""), md.status)


def cms(c, args):
    print("[miniblog] CMS")
    api = "/api/cms/v1"
    headers = {"X-CSRF-Token": c.csrf()}
    title = "Smoke page " + secrets.token_hex(3)
    slug = "smoke-" + secrets.token_hex(3)
    r = c.post_json(api + "/entries", {"type": "page", "slug": slug, "title": title, "summary": "From the smoke test",
                                        "body": "<p>Hello <b>CMS</b><script>alert(1)</script></p>"}, headers)
    if not check("page is created as a draft", r.status == 201, f"{r.status} {r.text[:300]}"):
        return
    entry = r.json()
    anon = Client(args.base)
    check("drafts are not public", anon.get("/pages/" + slug).status == 404)

    link = c.post_json(f"{api}/entries/{entry['id']}/preview", {}, headers)
    if check("preview link", link.status == 200, f"{link.status} {link.text[:200]}"):
        preview = anon.get(link.json()["url"])
        check("preview shows the draft to anyone with the link", preview.status == 200 and title in preview.text, preview.status)
        check("preview is never cached", "no-store" in preview.headers.get("Cache-Control", ""), preview.headers.get("Cache-Control"))
        check("preview is not indexed", "noindex" in preview.headers.get("X-Robots-Tag", ""), preview.headers.get("X-Robots-Tag"))
        check("preview sends no referrer", preview.headers.get("Referrer-Policy") == "no-referrer", preview.headers.get("Referrer-Policy"))
        check("a changed preview token is refused", anon.get(link.json()["url"] + "x").status == 404)

    r = c.post_json(f"{api}/entries/{entry['id']}/publish", {"version": entry["version"]}, headers)
    if not check("page is published", r.status == 200, f"{r.status} {r.text[:300]}"):
        return
    entry = r.json()
    stale = c.post_json(f"{api}/entries/{entry['id']}/unpublish", {"version": entry["version"] - 1}, headers)
    check("a stale version is a conflict", stale.status == 409, stale.status)
    page = anon.get("/pages/" + slug)
    check("published page renders in the theme", page.status == 200 and title in page.text and "<b>CMS</b>" in page.text, page.status)
    check("script was removed on save", "<script>alert(1)</script>" not in page.text)
    check("page is listed", title in anon.get("/pages").text)
    check("page is in the sitemap", any(u.endswith("/pages/" + slug) for u in sitemap_urls(anon)[1]))
    check("page is in llms.txt", "/pages/" + slug in anon.get("/llms.txt").text)
    check("page has a Markdown copy", anon.get("/pages/" + slug + ".md").status == 200)

    renamed = slug + "-new"
    r = c.post_json(f"{api}/entries/{entry['id']}/slug", {"slug": renamed, "version": entry["version"]}, headers)
    if check("slug is changed", r.status == 200, f"{r.status} {r.text[:200]}"):
        old = anon.get("/pages/" + slug)
        check("old slug redirects permanently", old.status == 301 and old.location.endswith("/pages/" + renamed), f"{old.status} {old.location}")
        entry = r.json()
        anon.get("/pages/" + renamed)  # now in the output cache
        saved = c.post_json(f"{api}/entries/{entry['id']}", {"title": title + " v2", "body": "<p>v2</p>", "version": entry["version"]}, headers, method="PUT")
        if check("a new revision is saved", saved.status == 200, f"{saved.status} {saved.text[:200]}"):
            check("drafts leave the live page alone", title + " v2" not in anon.get("/pages/" + renamed).text)
            published = c.post_json(f"{api}/entries/{entry['id']}/publish", {"version": saved.json()["version"]}, headers)
            check("publishing replaces the cached page at once", published.status == 200 and title + " v2" in anon.get("/pages/" + renamed).text, published.status)
    check("anonymous visitors cannot use the management API", anon.get(api + "/entries").status in (401, 403))
    return entry


def oidc(args):
    print("[miniblog] OpenID Connect provider")
    if not args.oidc_secret:
        print("  skip (no --oidc-secret)")
        return
    c = Client(args.base)
    discovery = c.get("/.well-known/openid-configuration")
    if not check("discovery document", discovery.status == 200, discovery.status):
        return
    meta = discovery.json()
    check("issuer is the public URL", meta["issuer"] == args.base.rstrip("/"), meta["issuer"])
    check("PKCE S256 only", meta.get("code_challenge_methods_supported") == ["S256"], meta.get("code_challenge_methods_supported"))
    jwks = c.get(urllib.parse.urlparse(meta["jwks_uri"]).path).json()
    check("JWKS has an ES256 key", any(k.get("alg") == "ES256" for k in jwks["keys"]), jwks)

    verifier = secrets.token_urlsafe(48)
    challenge = base64.urlsafe_b64encode(hashlib.sha256(verifier.encode()).digest()).rstrip(b"=").decode()
    state, nonce = secrets.token_urlsafe(12), secrets.token_urlsafe(12)
    query = urllib.parse.urlencode({"client_id": "demo-app", "response_type": "code", "redirect_uri": args.oidc_redirect,
                                    "scope": "openid profile email offline_access cms:write", "state": state, "nonce": nonce,
                                    "code_challenge": challenge, "code_challenge_method": "S256"})
    authorize_path = urllib.parse.urlparse(meta["authorization_endpoint"]).path
    r = c.get(authorize_path + "?" + query)
    check("authorize sends visitors to sign in", r.status == 302 and "/login" in r.location, f"{r.status} {r.location}")
    login_page = urllib.parse.urlparse(r.location)
    r = c.submit(login_page.path + "?" + login_page.query, "login", {"Login": "admin", "Password": args.admin_password})
    check("signs in at the provider", r.status == 303, f"{r.status} {r.text[:200]}")
    r = c.get(r.location)
    if r.status == 200:  # the first time: the consent page (remembered afterwards)
        consent = re.search(r'<form method="post" action="([^"]+)">(.*?)</form>', r.text, re.S)
        if not check("asks for consent", consent is not None and "Edit the site" in r.text, r.text[:300]):
            return
        fields = {html.unescape(n): html.unescape(v) for n, v in re.findall(r'<input type="hidden" name="([^"]+)" value="([^"]*)"', consent.group(2))}
        r = c.post(html.unescape(consent.group(1)), {**fields, "decision": "allow"})
    callback = urllib.parse.urlparse(r.location)
    params = dict(urllib.parse.parse_qsl(callback.query))
    check("redirects back with a code", r.status in (302, 303) and r.location.startswith(args.oidc_redirect) and "code" in params, f"{r.status} {r.location}")
    check("state and iss come back", params.get("state") == state and params.get("iss") == meta["issuer"], params)
    if "code" not in params:
        return

    basic = "Basic " + base64.b64encode(f"demo-app:{args.oidc_secret}".encode()).decode()
    token_path = urllib.parse.urlparse(meta["token_endpoint"]).path
    app = Client(args.base)
    r = app.post(token_path, {"grant_type": "authorization_code", "code": params["code"], "redirect_uri": args.oidc_redirect,
                              "code_verifier": verifier}, {"Authorization": basic})
    if not check("code is exchanged for tokens", r.status == 200, f"{r.status} {r.text[:300]}"):
        return
    tokens = r.json()
    check("tokens: access, id and refresh", all(k in tokens for k in ("access_token", "id_token", "refresh_token")), list(tokens))
    claims = json.loads(base64.urlsafe_b64decode(tokens["id_token"].split(".")[1] + "=="))
    check("ID token carries the nonce", claims.get("nonce") == nonce and claims.get("aud") == "demo-app", claims)
    bearer = {"Authorization": "Bearer " + tokens["access_token"]}
    userinfo = urllib.parse.urlparse(meta["userinfo_endpoint"]).path
    info = app.get(userinfo, bearer)
    check("userinfo", info.status == 200 and info.json().get("sub") == claims.get("sub"), info.status)
    title = "Written by the app " + secrets.token_hex(3)
    created = app.post_json("/api/cms/v1/entries", {"type": "page", "title": title, "body": "<p>via OIDC</p>"}, bearer)
    check("the token edits pages through the CMS API (cms:write)", created.status == 201, f"{created.status} {created.text[:300]}")

    r = app.post(token_path, {"grant_type": "refresh_token", "refresh_token": tokens["refresh_token"]}, {"Authorization": basic})
    rotated = r.json() if r.status == 200 else {}
    check("refresh token rotates", rotated.get("refresh_token") not in (None, tokens["refresh_token"]), f"{r.status} {r.text[:200]}")
    if not rotated:
        return
    fresh = {"Authorization": "Bearer " + rotated["access_token"]}
    check("the new access token works", app.get(userinfo, fresh).status == 200)
    revoke = app.post(urllib.parse.urlparse(meta["revocation_endpoint"]).path, {"token": rotated["refresh_token"]}, {"Authorization": basic})
    check("revocation", revoke.status == 200, revoke.status)
    check("tokens of a revoked grant stop working", app.get(userinfo, fresh).status == 401)
    # Last: a second use of the code is refused (and would revoke everything it issued).
    again = app.post(token_path, {"grant_type": "authorization_code", "code": params["code"], "redirect_uri": args.oidc_redirect,
                                  "code_verifier": verifier}, {"Authorization": basic})
    check("a code works only once", again.status == 400, again.status)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("site", choices=["starter", "miniblog"])
    parser.add_argument("base")
    parser.add_argument("--mailpit")
    parser.add_argument("--admin-password")
    parser.add_argument("--oidc-secret", default="miniblog-demo-oidc-client-secret-change-me")
    parser.add_argument("--oidc-redirect", default="http://127.0.0.1:5099/callback")
    args = parser.parse_args()
    try:
        (starter if args.site == "starter" else miniblog)(args)
    except Exception as e:  # a crash in the script is a failure too
        check("smoke test ran to the end", False, repr(e))
    print(f"\n{args.site}: {'FAILED: ' + ', '.join(FAILURES) if FAILURES else 'all checks passed'}")
    sys.exit(1 if FAILURES else 0)


if __name__ == "__main__":
    main()
