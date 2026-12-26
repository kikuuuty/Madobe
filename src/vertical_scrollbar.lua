-- Install or remove the observer for a single UI.
local channel, enabled, generation = ...
local api, fn = vim.api, vim.fn
local key = 'madobe.vertical_scrollbar.' .. channel
local existing = package.loaded[key]
if existing then existing.stop() end
if not enabled then return end
local group = api.nvim_create_augroup('MadobeVerticalScrollbar' .. channel, {})
local namespace = api.nvim_create_namespace(key)
local pending, detached, previous = false, false, nil
local applied = {}

-- In a short buffer a single wrapped line can fill several screens. Use
-- screen-row units here; never walk a large buffer to measure its scrollbar.
local function wrapped_rows(win, lines, height)
  if vim.wo[win].wrap and lines <= height then
    return api.nvim_win_text_height(win, {}).all
  end
end

local function pane_view(info)
  local win, buf = info.winid, info.bufnr
  local first, lines = info.topline, api.nvim_buf_line_count(buf)
  local wrapped = wrapped_rows(win, lines, info.height)
  local top, rows
  if wrapped and first == 1 and wrapped <= info.height then
    top, rows, lines = 0, wrapped, wrapped
  elseif wrapped then
    local view = api.nvim_win_call(win, fn.winsaveview)
    lines = wrapped
    top = math.max(0, api.nvim_win_text_height(win, {end_row=first-1, end_vcol=view.skipcol}).all - view.topfill)
    rows = math.max(1, math.min(info.height, lines-top))
  else
    top = math.max(0, first-1)
    rows = math.max(1, math.min(info.botline, lines)-top)
  end
  local edge = info.wincol-1 + info.width
  return {win, buf, top, rows, lines, applied[win] or 0,
    info.winrow-1 + info.winbar, edge, info.height, edge == vim.o.columns}
end

local function update()
  pending = false
  if detached then return end
  local panes, covers, retained = {}, {}, {}
  for _,win in ipairs(api.nvim_tabpage_list_wins(0)) do
    local config = api.nvim_win_get_config(win)
    if config.relative == '' and not config.external then
      panes[#panes+1] = pane_view(fn.getwininfo(win)[1])
      retained[win] = applied[win]
    elseif not config.hide and not config.external then
      local pos = api.nvim_win_get_position(win)
      -- Include the border so a native control never paints over a floating window.
      local border = config.border and #config.border > 0 and 2 or 0
      covers[#covers+1] = {pos[1], pos[2], config.height+border, config.width+border}
    end
  end
  applied = retained
  if fn.pumvisible() == 1 then
    local p = fn.pum_getpos()
    if p.row then
      local extra = (p.scrollbar == true or p.scrollbar == 1) and 1 or 0
      covers[#covers+1] = {p.row, p.col, p.height, p.width + extra}
    end
  end
  local snapshot = {panes, covers}
  if not vim.deep_equal(snapshot, previous) then
    previous = snapshot
    vim.rpcnotify(channel, 'madobe_vertical_scrollbar_view', generation, panes, covers)
  end
end

local function schedule()
  if not pending and not detached then
    pending = true
    vim.schedule(update)
  end
end

-- Walk at most one screen backwards, skipping folded ranges in one step.
local function page_top(win, bottom, height)
  local first = math.max(1, bottom-height+1)
  local span = api.nvim_win_text_height(win, {start_row=first-1, end_row=bottom-1}).all
  if span == height and fn.foldclosed(first) < 0 then return first end
  local line, top = bottom, bottom
  while line > 0 and height > 0 do
    local fold = fn.foldclosed(line)
    if fold >= 1 then line = fold end
    local rows = api.nvim_win_text_height(win, {start_row=line-1, end_row=line-1}).all
    if rows > height then break end
    height, top, line = height-rows, line, line-1
  end
  return top
end

local function wrapped_position(win, lines, row)
  local low, high = 1, lines
  while low < high do
    local mid = math.floor((low + high) / 2)
    if api.nvim_win_text_height(win, {end_row=mid-1}).all > row then high = mid else low = mid+1 end
  end
  local line = low
  if api.nvim_win_text_height(win, {end_row=line-1, end_vcol=0}).all >= row then return line, 0 end
  low, high = 1, math.max(1, fn.virtcol({line, '$'})-1)
  while low < high do
    local mid = math.floor((low + high) / 2)
    if api.nvim_win_text_height(win, {end_row=line-1, end_vcol=mid}).all > row then high = mid else low = mid+1 end
  end
  return line, low-1
end

local function seek(win, buf, target, align_bottom)
  local view = fn.winsaveview()
  local lines = api.nvim_buf_line_count(buf)
  local height = fn.winheight(0)
  local wrapped = wrapped_rows(win, lines, height)
  if wrapped then
    if wrapped <= height then return end
    local top = math.max(0, math.min(wrapped-height, align_bottom and target-height+1 or target))
    view.topline, view.skipcol = wrapped_position(win, lines, top)
    local cursor = api.nvim_win_text_height(win, {end_row=view.lnum-1, end_vcol=fn.virtcol('.')}).all-1
    if cursor < top or cursor >= top+height then
      local row, col = wrapped_position(win, lines, top+math.floor(height/2))
      view.lnum, view.col = row, math.max(0, fn.virtcol2col(win, row, col+1)-1)
      view.coladd, view.curswant = 0, col
    end
    fn.winrestview(view)
    return
  end
  local anchor = math.min(target + 1, lines)
  local top = align_bottom and page_top(win, anchor, height) or anchor
  local bottom = align_bottom and anchor or math.min(lines, top+height-1)
  local margin = math.min(vim.o.scrolloff, math.floor((bottom-top)/2))
  -- If the cursor must move on a drag to the end, anchor it to EOF.
  if align_bottom and anchor == lines and view.lnum < top then
    view.lnum = bottom
  else
    view.lnum = math.max(top + margin, math.min(view.lnum, bottom-margin))
  end
  view.topline, view.topfill, view.skipcol = top, 0, 0
  fn.winrestview(view)
end

local function scroll(win, buf, target, align_bottom, request)
  if not api.nvim_win_is_valid(win) or api.nvim_win_get_tabpage(win) ~= api.nvim_get_current_tabpage()
      or api.nvim_win_get_buf(win) ~= buf then return end
  local config = api.nvim_win_get_config(win)
  if config.relative ~= '' or config.external then return end
  applied[win] = request
  schedule()
  api.nvim_win_call(win, function() seek(win, buf, target, align_bottom) end)
end

-- Closing a fold or changing text can redraw the window without WinScrolled.
-- Schedule once per redraw batch, outside the drawing callback.
api.nvim_set_decoration_provider(namespace, {on_win=function()
  schedule()
  return false
end})
api.nvim_create_autocmd({'WinScrolled','WinResized','WinEnter','WinClosed','TabEnter','BufWinEnter','CompleteChanged','CompleteDone'}, {group=group, callback=schedule})
local function stop()
  detached = true
  package.loaded[key] = nil
  api.nvim_set_decoration_provider(namespace, {})
  api.nvim_del_augroup_by_id(group)
end
package.loaded[key] = {scroll=scroll, stop=stop}
api.nvim_create_autocmd('UILeave', {group=group, callback=function()
  if vim.v.event.chan == channel then stop() end
end})
schedule()
