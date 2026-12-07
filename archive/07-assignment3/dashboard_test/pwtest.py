import asyncio, sys, json
from playwright.async_api import async_playwright
async def main():
    async with async_playwright() as p:
        b = await p.chromium.launch(executable_path="/opt/pw-browsers/chromium" if False else None)
        ctx = await b.new_context(viewport={"width":1500,"height":1000}, accept_downloads=True)
        pg = await ctx.new_page()
        errs=[]; pg.on("console", lambda m: errs.append(m.text) if m.type in("error","warning") else None); pg.on("pageerror", lambda e: errs.append("PAGEERR "+str(e)))
        await pg.goto("http://127.0.0.1:8099/admin"); await pg.wait_for_timeout(4000)
        await pg.screenshot(path="shot_main.png")
        print("conn:", await pg.inner_text("#pConn"), "| vars:", await pg.inner_text("#kVars"), "| na:", await pg.inner_text("#kNa"), "| air:", await pg.inner_text("#airName"), await pg.inner_text("#airSrc"))
        # take camera 3 via click
        await pg.click(".tile:nth-child(3)"); await pg.wait_for_timeout(900)
        print("after click tile3:", await pg.inner_text("#airName"), await pg.inner_text("#airSrc"), await pg.inner_text("#pModeV"))
        await pg.keyboard.press("4"); await pg.wait_for_timeout(900); print("key 4:", await pg.inner_text("#airName"))
        await pg.click("#bLearned"); await pg.wait_for_timeout(700); await pg.click("#bAuto"); await pg.wait_for_timeout(900)
        print("auto:", await pg.inner_text("#pModeV"), "|", await pg.inner_text("#airSrc"))
        # chart a variable + filter
        await pg.fill("#filter","subj1.speed"); await pg.wait_for_timeout(300)
        await pg.click("tr[data-n='subj1.speed']"); await pg.wait_for_timeout(1500)
        await pg.fill("#filter",""); 
        # downloads
        async with pg.expect_download() as d: await pg.click("#bCsv")
        dl = await d.value; await dl.save_as("dl_session.csv"); print("csv download:", dl.suggested_filename)
        await pg.click("#bRecCsv"); await pg.wait_for_timeout(2500); await pg.click("#bRecCsv")
        async with pg.expect_download() as d: await pg.click("#bDlCsv")
        dl = await d.value; await dl.save_as("dl_browser.csv")
        async with pg.expect_download() as d: await pg.click("#bSheet")
        dl = await d.value; await dl.save_as("dl_sheet.png")
        await pg.click("#bSave"); await pg.wait_for_timeout(600); print("toast:", await pg.inner_text("#toast"))
        await pg.fill("#markText","test overtake"); await pg.click("#bMark"); await pg.wait_for_timeout(500)
        # clip 
        await pg.select_option("#clipLen","10"); await pg.click("#bClip"); await pg.wait_for_timeout(3000)
        async with pg.expect_download(timeout=20000) as d: await pg.click("#bClip")
        dl = await d.value; await dl.save_as("dl_clip.webm")
        await pg.wait_for_timeout(500)
        await pg.click("#mvSharp"); await pg.wait_for_timeout(2500); await pg.screenshot(path="shot_sharp.png")
        await pg.click("#mvPanel"); await pg.wait_for_timeout(1500)
        await pg.click("#bOpen"); await pg.wait_for_timeout(500)
        await pg.screenshot(path="shot_full.png", full_page=True)
        await pg.set_viewport_size({"width":390,"height":844}); await pg.wait_for_timeout(600); await pg.screenshot(path="shot_phone.png")
        print("log:", await pg.inner_text("#logCount"))
        print("ERRORS:", errs[:10])
        await b.close()
asyncio.run(main())
