set nowrap nonumber norelativenumber nofoldenable laststatus=0 noshowmode signcolumn=no scrolloff=0
set guifont=Consolas:h12
let phrase = $MADOBE_TEST_SCROLL ==# 'Japanese' ? '編集画面で高速にスクロールした場合の応答時間を測定します。' : 'Measuring continuous scrolling in the editor. '
call setline(1, map(range(1,2000), 'printf("SCROLL%06d  local value_%06d = ",v:val,v:val) . repeat(phrase,5)'))
normal! ggzt
nnoremap s 3<C-e>
nnoremap q <Cmd>qa!<CR>
