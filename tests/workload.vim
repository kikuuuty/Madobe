set nomodeline nowrap number numberwidth=7 norelativenumber nofoldenable laststatus=0 cmdheight=1 noshowmode signcolumn=no scrolloff=0
set guifont=Consolas:h12
syntax enable
execute 'silent edit ' . fnameescape($MADOBE_WORKLOAD)
if expand('%:e') ==# 'txt'
  setlocal syntax=OFF
else
  let &l:syntax = expand('%:e')
endif
call writefile([string(getpid()), string(line('$'))], 'child.txt')
normal! ggzt
nnoremap s 3<C-e>
nnoremap r 3<C-y>
nnoremap a <Cmd>normal! ggzt<CR>
nnoremap m <Cmd>execute 'normal! ' . $MADOBE_MIDDLE . 'Gzt'<CR>
nnoremap b <Cmd>normal! Gzb<CR>
nnoremap q <Cmd>qa!<CR>
