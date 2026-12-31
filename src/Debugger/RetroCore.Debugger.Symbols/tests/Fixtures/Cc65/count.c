/* Counts in C, to see which lines cc65 writes. */
unsigned char total;

static unsigned char add(unsigned char a, unsigned char b)
{
    return a + b;
}

int main(void)
{
    unsigned char i;
    for (i = 0; i < 3; ++i) {
        total = add(total, i);
    }
    return 0;
}
