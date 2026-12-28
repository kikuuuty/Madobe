set nowrap nonumber norelativenumber nofoldenable laststatus=0 noshowmode signcolumn=no scrolloff=0
set guifont=Consolas:h12
let phrase = $MADOBE_TEST_SCROLL ==# 'Japanese' ? '編集画面で高速にスクロールした場合の応答時間を測定します。' : 'Measuring continuous scrolling in the editor. '
call setline(1, map(range(1,2000), 'printf("SCROLL%06d  local value_%06d = ",v:val,v:val) . repeat(phrase,5)'))
normal! ggzt
nnoremap s 3<C-e>
nnoremap q <Cmd>qa!<CR>

" Encode the top row as seven solid cells for the paced desktop test only.
function! StartPacedScroll()
  highlight BenchZero guifg=#0060ff guibg=#0060ff
  highlight BenchOne guifg=#00ce68 guibg=#00ce68
  call matchadd('BenchZero', '\%>12c\%<20c0')
  call matchadd('BenchOne', '\%>12c\%<20c1')
  for i in range(0,120)
    let n = 1 + i*3
    call setline(n, printf('SCROLL%06d%07b', n, i) . getline(n)[19:])
  endfor
  normal! ggzt
endfunction
nnoremap f <Cmd>call StartPacedScroll()<CR>
